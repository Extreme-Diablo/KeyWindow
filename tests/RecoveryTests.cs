using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace KeyWindow
{
    internal static class RecoveryTests
    {
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd,uint flags);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd,int command);
        const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        static string processName,state,file;
        static readonly List<string> events=new List<string>();

        sealed class PrivateGame : Form
        {
            internal bool ActivatedByHelper;
            internal PrivateGame()
            {
                Text="KeyWindow private recovery test";
                ShowInTaskbar=false;
                Opacity=0;
                StartPosition=FormStartPosition.Manual;
                var area=Screen.PrimaryScreen.WorkingArea;
                Bounds=new Rectangle(area.Left+42,area.Top+44,330,240);
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get{
                    var p=base.CreateParams;
                    p.ExStyle|=0x08000020; // no activation, no mouse interaction
                    return p;
                }
            }
            protected override void WndProc(ref Message m)
            {
                if(m.Msg==7 || m.Msg==0x100 || m.Msg==0x101)ActivatedByHelper=true;
                base.WndProc(ref m);
            }
        }

        static Target PrivateTarget(PrivateGame game)
        {
            var demo=Target.ForTest(game.Handle);
            var ctor=typeof(Target).GetConstructor(Private,null,
                new[]{typeof(IntPtr),typeof(uint),typeof(bool),typeof(string)},null);
            var target=(Target)ctor.Invoke(new object[]{game.Handle,demo.Pid,false,game.Text});
            typeof(Target).GetProperty("IsGame").GetSetMethod(true).Invoke(target,new object[]{true});
            return target;
        }
        static void Check(bool ok,string result)
        {
            if(!ok)throw new Exception(result);
            Console.WriteLine("PASS "+result);
        }
        static bool Outside(Form game){return MonitorFromWindow(game.Handle,0)==IntPtr.Zero;}
        static void Write(string action,string detail){events.Add(action);}
        static AimSession.Parking Open()
        {
            var parking=new AimSession.Parking(processName);
            parking.EnableRecovery(state,Write);
            return parking;
        }
        static AimSession.Parking MoveAway(PrivateGame game)
        {
            var parking=Open();
            parking.Minimize(PrivateTarget(game),false);
            if(!parking.Parked || !Outside(game) || !File.Exists(file))throw new Exception("Could not park private window");
            return parking;
        }
        static void Run()
        {
            using(var game=new PrivateGame()){
                game.Show();
                Application.DoEvents();
                Rectangle home=game.Bounds;
                var parking=Open();
                parking.Minimize(Target.ForTest(game.Handle),false);
                Check(!parking.Parked && !File.Exists(file),"A test receiver never creates a recovery record");
                parking.Minimize(PrivateTarget(game),true);
                Check(parking.Native && !File.Exists(file),"Native minimize skips the off-screen recovery file");
                parking.Restore();
                parking=MoveAway(game);
                parking.Restore();
                Check(home==game.Bounds && !File.Exists(file),"Normal restoration removes only the completed move");

                // Simulate another helper process by dropping the original parking state.
                MoveAway(game);
                game.Text+=" new title";
                events.Clear();
                parking=Open();
                parking.RecoverPending();
                Check(!parking.Parked && !parking.RecoveryPending && parking.RecoveryError==null &&
                    !File.Exists(file) && !Outside(game) && home==game.Bounds &&
                    events.Count==1 && events[0]=="비정상 종료 복구",
                    "Restart restores the exact window once without requiring the previous title or profile");

                MoveAway(game);
                game.Left=home.X+35;game.Top=home.Y+40;
                Rectangle changed=game.Bounds;
                Open();
                Check(game.Bounds==changed && !File.Exists(file),"An already visible game keeps its new position");

                MoveAway(game);
                var parts=File.ReadAllText(file).Split(' ');
                parts[2]="1"; // PID and HWND match but process creation time differs.
                File.WriteAllText(file,string.Join(" ",parts));
                Open();
                Check(Outside(game) && !File.Exists(file),"A reused process ID or window handle is ignored");
                game.Bounds=home;

                MoveAway(game);
                new AimSession.Parking().EnableRecovery(state,Write);
                Check(Outside(game) && !File.Exists(file),"Production recovery rejects another executable");
                game.Bounds=home;

                MoveAway(game);
                ShowWindow(game.Handle,7);
                Application.DoEvents();
                parking=Open();
                Check(PrivateTarget(game).Minimized && parking.RecoveryPending && File.Exists(file),
                    "Restart never undoes a Windows minimize or discards its pending move");
                ShowWindow(game.Handle,4);
                Application.DoEvents();
                parking.RecoverPending();
                Check(!Outside(game) && !parking.RecoveryPending && !File.Exists(file),
                    "A pending off-screen move resolves after a user restore");
                game.Bounds=home;

                MoveAway(game);
                parts=File.ReadAllText(file).Split(' ');
                parts[6]="-5000000";parts[8]="-4999760";
                File.WriteAllText(file,string.Join(" ",parts));
                Open();
                Check(!Outside(game) && !File.Exists(file),"A disconnected original monitor falls back to the primary screen");
                game.Bounds=home;

                MoveAway(game);
                events.Clear();
                using(File.Open(file,FileMode.Open,FileAccess.Read,FileShare.None)){
                    parking=Open();
                    parking.RecoverPending();
                    Check(Outside(game) && parking.RecoveryPending && parking.RecoveryError!=null &&
                        events.Count==1 && events[0]=="비정상 종료 복구 실패",
                        "A locked record is retried without repeated warning logs");
                }
                parking.RecoverPending();
                Check(!parking.RecoveryPending && !File.Exists(file) && !Outside(game) && parking.RecoveryError==null,
                    "Pending recovery succeeds once a transient file lock clears");
                File.WriteAllText(file,"not a window record");
                Check(!Open().RecoveryPending && !File.Exists(file),"A corrupt recovery record cannot move a window");

                Directory.CreateDirectory(file);
                parking=Open();
                bool rejected=false;
                try{parking.Minimize(PrivateTarget(game),false);}
                catch(InvalidOperationException){rejected=true;}
                Check(rejected && !parking.Parked && !Outside(game) && parking.RecoveryError!=null,
                    "No off-screen move is attempted if its record cannot be committed");
                Directory.Delete(file);
                Check(!game.ActivatedByHelper && !File.Exists(state),"Recovery sends no input, never focuses the target and leaves session state alone");
            }
        }

        [STAThread] public static int Main()
        {
            string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Recovery-"+Guid.NewGuid().ToString("N"));
            try{
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Directory.CreateDirectory(dir);
                state=Path.Combine(dir,"KeyWindow.state");
                file=Path.ChangeExtension(state,".recovery");
                using(var process=Process.GetCurrentProcess())processName=process.ProcessName;
                Run();
                return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}
            finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
        }
    }
}
