using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace KeyWindow
{
    internal static class DiagnosticsTests
    {
        const BindingFlags Private=BindingFlags.NonPublic|BindingFlags.Instance;
        static T Get<T>(object obj,string name)
        {
            return (T)obj.GetType().GetField(name,Private).GetValue(obj);
        }
        static object Call(MainForm form,string name,params object[] args)
        {
            return typeof(MainForm).GetMethod(name,Private).Invoke(form,args);
        }
        static void Check(bool ok,string description)
        {
            if(!ok)throw new Exception(description);
            Console.WriteLine("PASS "+description);
        }
        static void Tick(MainForm form,long now,params Keys[] keys)
        {
            form.SampleControls(true,k=>keys.Contains(k),now);
            Application.DoEvents();
        }
        static void Capture(DiagnosticsForm view)
        {
            using(var image=new Bitmap(view.Width,view.Height)){
                view.DrawToBitmap(image,new Rectangle(Point.Empty,view.Size));
                image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"diagnostics.png"));
            }
        }
        static void Exercise()
        {
            using(var receiver=new ReceiverForm())
            using(var form=new MainForm()){
                Get<Timer>(form,"timer").Stop();
                string example=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "..","ini","연속키예제.ini"));
                if(File.Exists(example))form.Display(Profile.Read(example),example);
                else form.Display(TestProfiles.WithRules(),null);
                form.SetStylePreference(AppStyle.Dark,()=>false);
                Call(form,"BuildTrayMenu");
                var command=Get<ContextMenuStrip>(form,"trayMenu").Items.OfType<ToolStripMenuItem>()
                    .Single(item=>item.Text=="실행 상태 진단");
                Check(Get<DiagnosticsForm>(form,"diagnostics")==null,"Diagnostics are lazy before the tray command");
                command.PerformClick();
                var view=Get<DiagnosticsForm>(form,"diagnostics");
                string title="실행 상태 진단 · KeyWindow "+BuildVersion.Number;
                Check(view.Text==title,"Diagnostics title displays the current build version before binding");
                Check(view.Visible && view.Owner==null && view.ShowInTaskbar && Get<Timer>(view,"refresh").Enabled &&
                    view.WindowName.Text=="대상 미지정" && view.Response.Text=="확인할 창 없음" &&
                    view.Error.Text=="이전 오류 없음" && view.StopReason.Text=="중지 기록 없음" &&
                    view.Recovery.Text=="복구 기록 없음","Diagnostics open without a target or fictitious history");
                typeof(MainForm).GetField("target",Private).SetValue(form,Target.ForTest(receiver.Handle));
                Call(form,"UpdateView");
                Call(form,"ScheduleAfter",30,0L);
                Tick(form,0);Tick(form,20,Keys.F1,Keys.F5);Tick(form,40);
                var engine=Get<Engine>(form,"engine");
                int count=engine.Count;
                Call(form,"UpdateDiagnostics",view);
                Check(view.Status.Text.Contains("실행 중") && view.Response.Text.Contains("테스트") &&
                    view.Schedule.Text.Contains("남음") && view.Schedule.Text.Contains("귀환 키 T") && view.Aim.Text.Contains("테스트") &&
                    engine.FourHeld && engine.Count==count,"Diagnostics observe the private receiver without sending keys");
                Capture(view);
                form.SetStylePreference(AppStyle.Light,()=>false);
                Check(view.BackColor==Surface.Back.Value && view.Status.ForeColor==Surface.Accent.Value,
                    "Style changes also update the open diagnostics window");
                view.Hide();
                Check(!Get<Timer>(view,"refresh").Enabled,"A hidden diagnostics window suspends polling");
                view.Show();
                view.Close();
                Check(view.IsDisposed && Get<DiagnosticsForm>(form,"diagnostics")==null && engine.Running,
                    "Closing diagnostics releases the window without interrupting the run");
                Tick(form,70,Keys.F2);
                var message=Message.Create(form.Handle,0x100,new IntPtr((int)Keys.D),IntPtr.Zero);
                Check((bool)Call(form,"ProcessCmdKey",message,Keys.Control|Keys.D),"Helper shortcut opens diagnostics");
                view=Get<DiagnosticsForm>(form,"diagnostics");
                Check(view.Text==title,"Diagnostics retain the running version when reopened with Ctrl+D");
                Check(view.StopReason.Text.Contains("F2") && view.Error.Text=="이전 오류 없음" &&
                    view.Schedule.Text=="예약 없음","A stop while closed is retained separately from errors");
                Tick(form,80);Tick(form,90,Keys.F1);
                Call(form,"Fail",new InvalidOperationException("전송 실패 (5)"));
                Call(form,"RecordRecovery","게임 창 복구");
                Call(form,"UpdateDiagnostics",view);
                Check(view.Error.Text.Contains("전송 실패") && view.Recovery.Text.Contains("게임 창 복구") &&
                    view.StopReason.Text.Contains("전송 실패"),"Input failure, recovery and last stop are distinct events");
                receiver.Dispose();
                Call(form,"UpdateDiagnostics",view);
                Check(view.WindowName.Text.Contains("연결 끊김") && view.Response.Text=="확인할 창 없음",
                    "A disappeared receiver is not reported as responsive");
            }
        }
        [STAThread] public static int Main()
        {
            try{
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Exercise();
                return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}
