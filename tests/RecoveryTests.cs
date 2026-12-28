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
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        static string processName,state,file;
        static readonly List<string> events=new List<string>();

        sealed class PrivateGame : Form
        {
            internal bool ActivatedByHelper;
            [StructLayout(LayoutKind.Sequential)]
            struct Rect { public int left,top,right,bottom; }
            Size extraFrame;
            internal void WidenFrame()
            {
                extraFrame=new Size(16,12);
                Size+=extraFrame;
            }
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
                if(m.Msg==0x83 && !extraFrame.IsEmpty){
                    // The mixed-DPI log showed a 2px left and 7px top inset change.
                    // Keep the client size intact while enlarging the frame on all sides.
                    var client=(Rect)Marshal.PtrToStructure(m.LParam,typeof(Rect));
                    client.left+=2;
                    client.top+=7;
                    client.right-=extraFrame.Width-2;
                    client.bottom-=extraFrame.Height-7;
                    Marshal.StructureToPtr(client,m.LParam,false);
                }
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
        static void FitHome()
        {
            var left=new Rectangle(-1920,-480,1600,900);
            var saved=new Rectangle(-1200,-360,640,360);
            Check(AimSession.FitHome(saved,left,36)==saved &&
                AimSession.FitHome(new Rectangle(-1200,-455,640,360),left,36)==new Rectangle(-1200,-444,640,360) &&
                AimSession.FitHome(new Rectangle(-2200,-360,640,360),left,36)==new Rectangle(-1920,-360,640,360),
                "Negative monitor coordinates move only as far as needed to expose the caption and client");
            var work=new Rectangle(100,60,1280,720);
            Check(AimSession.FitHome(new Rectangle(1100,650,640,360),work,40)==new Rectangle(740,420,640,360) &&
                AimSession.FitHome(new Rectangle(-1200,-360,1280,680),work,40)==new Rectangle(100,100,1280,680),
                "A smaller display fits the right and bottom edges and reserves exactly the caption height");
            Check(AimSession.FitHome(new Rectangle(300,240,1440,360),work,40)==new Rectangle(100,240,1440,360) &&
                AimSession.FitHome(new Rectangle(300,240,640,681),work,40)==new Rectangle(300,100,640,681) &&
                AimSession.FitHome(new Rectangle(300,240,1920,1080),work,40)==new Rectangle(100,100,1920,1080),
                "A client exceeding either or both axes keeps its size and aligns only the overflowing axes");
        }
        static void ChangedFrame()
        {
            var previous=SetThreadDpiAwarenessContext(new IntPtr(-4));
            try{
                using(var game=new PrivateGame()){
                    game.Show();
                    Application.DoEvents();
                    var home=game.RectangleToScreen(game.ClientRectangle);
                    var original=game.Size;
                    var parking=MoveAway(game);
                    game.WidenFrame();
                    var widened=game.Size;
                    events.Clear();
                    Check(Outside(game) && widened!=original && game.ClientSize==home.Size,
                        "The parked private window changes frame dimensions without changing its client size");
                    parking.Restore();
                    Check(!parking.Parked && !Outside(game) && game.Size==widened &&
                        game.RectangleToScreen(game.ClientRectangle)==home && events.Contains("창 복원 보정") &&
                        !game.ActivatedByHelper && !File.Exists(file),
                        "Restore preserves the client origin and size despite a new frame, without focus or input");
                }
            }finally{SetThreadDpiAwarenessContext(previous);}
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

                bool shifted=false,declined=false;
                EventHandler shift=delegate{
                    if(shifted || !Outside(game))return;
                    shifted=true;
                    game.Left+=12;
                };
                game.LocationChanged+=shift;
                try{parking.Minimize(PrivateTarget(game),false);}
                catch(InvalidOperationException e){declined=e.Message.Contains("복구 기록");}
                finally{game.LocationChanged-=shift;}
                Check(shifted && declined && !parking.Parked && home==game.Bounds && !File.Exists(file),
                    "An unexpected off-screen position is restored before it can invalidate crash recovery");

                MoveAway(game);
                var legacy=File.ReadAllText(file).Split(' ');
                legacy[0]="KeyWindowParking/1";
                File.WriteAllText(file,string.Join(" ",legacy,0,10));
                Open();
                Check(!File.Exists(file) && !Outside(game) && game.Bounds==home,
                    "A previous-version recovery record can still restore the matching game");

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
                FitHome();
                ChangedFrame();
                Run();
                return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}
            finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
        }
    }
}
