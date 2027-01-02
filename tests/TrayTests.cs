using System;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace KeyWindow
{
    internal static class TrayTests
    {
        const BindingFlags Private=BindingFlags.NonPublic|BindingFlags.Instance;
        [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="GetWindowLongW")]
        static extern int GetWindowLong(IntPtr window,int index);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr GetWindow(IntPtr window,uint command);
        static bool Switchable(Form view)
        {
            // Inspect the shell-facing HWND without sending Alt+Tab or changing focus.
            const int appWindow=0x40000,toolWindow=0x80,noActivate=0x08000000;
            if(!view.Visible || !view.ShowInTaskbar || view.Owner!=null || view.ContainsFocus)return false;
            int style=GetWindowLong(view.Handle,-20);
            return GetWindow(view.Handle,4)==IntPtr.Zero && (style&(appWindow|toolWindow|noActivate))==appWindow;
        }
        static T Get<T>(MainForm f,string name)
        {
            return (T)typeof(MainForm).GetField(name,Private).GetValue(f);
        }
        static void Call(MainForm f,string name,params object[] args)
        {
            typeof(MainForm).GetMethod(name,Private).Invoke(f,args);
        }
        static void Check(bool success,string label)
        {
            if(!success)throw new Exception(label);
            Console.WriteLine("PASS "+label);
        }
        static void Tick(MainForm f,long now,params Keys[] keys)
        {
            f.SampleControls(true,k=>keys.Contains(k),now);
            Application.DoEvents();
        }
        static void Bind(MainForm f,Target t)
        {
            Get<Timer>(f,"timer").Stop();
            if(f.Handle==IntPtr.Zero || f.Visible)throw new Exception("Expected a private form");
            typeof(MainForm).GetField("target",Private).SetValue(f,t);
            Call(f,"UpdateView");
        }
        static void Commands()
        {
            using(var r=new ReceiverForm())
            using(var f=new MainForm()){
                var p=TestProfiles.WithRules();
                p.MinPress=p.MaxPress=20;
                foreach(var row in p.Rules)row.Pause=false;
                var seq=new KeySequence{Trigger=Keys.F5,Slot=1,Steps={
                    new SequenceStep{Key=Keys.A,WaitMs=100},new SequenceStep{Key=Keys.B,WaitMs=100}}};
                p.Sequences.Add(seq);
                f.Display(p,null);
                Bind(f,Target.ForTest(r.Handle));
                Call(f,"BuildTrayMenu");
                Call(f,"RefreshTrayMenu",0L);
                var pause=Get<ToolStripMenuItem>(f,"pauseItem");
                var stop=Get<ToolStripMenuItem>(f,"stopItem");
                var files=Get<ToolStripMenuItem>(f,"filesItem");
                var recovery=Get<ToolStripMenuItem>(f,"recoverItem");
                Check(!pause.Enabled && !stop.Enabled && !recovery.Enabled && files.Enabled,
                    "Tray commands reflect idle test binding without publishing a shell icon");
                int warnings=0;
                f.ProblemReported+=delegate{warnings++;};
                Call(f,"ScheduleAfter",30,0L);
                Tick(f,0);Tick(f,20,Keys.F1,Keys.F5);Tick(f,40);
                var engine=Get<Engine>(f,"engine");
                Call(f,"RefreshTrayMenu",1020L);
                Check(engine.FourHeld && engine.IsSequenceRunning(seq) && pause.Enabled && stop.Enabled &&
                    !files.Enabled && !recovery.Enabled && Get<ToolStripMenuItem>(f,"trayStatus").Text.Contains("00:00:01") &&
                    Get<ToolStripMenuItem>(f,"scheduleItem").Text.Contains("00:29:59"),
                    "A preselected duration starts with actual input and tray elapsed time");
                Call(f,"ToggleTrayPause",60L);
                int count=engine.Count;
                Tick(f,3000,Keys.F1,Keys.F5);
                Call(f,"RefreshTrayMenu",3000L);
                Check(f.TaskbarState==8 && engine.Running && !engine.FourHeld && engine.Count==count &&
                    pause.Text=="재개" && engine.Progress(seq,3000).Value.RemainingMs==80,
                    "Tray pause suspends even exempt holds, freezes sequence waits and ignores fresh starts");
                Call(f,"ToggleTrayPause",3040L);
                Tick(f,3040);Tick(f,3119);
                Check(engine.FourHeld && engine.FourCount==2 && engine.PressCount(Keys.B)==0 && f.TaskbarState==4,
                    "Tray resume restores holds once and respects remaining sequence time");
                Tick(f,3120);
                Check(engine.PressCount(Keys.B)==1,"The next sequence step resumes at the remaining deadline");
                Call(f,"ToggleTrayPause",3200L);
                Tick(f,1800019);
                Check(engine.Running,"No scheduled stop before the deadline");
                Tick(f,1800020,Keys.F1);
                Tick(f,1800200,Keys.F1);
                Check(!engine.Running && !engine.FourHeld && !Get<StopSchedule>(f,"schedule").Armed &&
                    !Get<bool>(f,"trayPaused") && f.TaskbarState==0 && Get<Target>(f,"target").Window==r.Handle,
                    "Schedule stops during a tray pause without rearming held start keys");
                Tick(f,1800300);Tick(f,1800320,Keys.F5);
                Call(f,"ScheduleAfter",15,1800320L);
                Call(f,"RefreshTrayMenu",1800330L);
                Get<ToolStripMenuItem>(f,"cancelItem").PerformClick();
                Check(!Get<StopSchedule>(f,"schedule").Armed && f.TaskbarState==4,
                    "Cancelling a scheduled stop leaves the standalone sequence running");
                Call(f,"ScheduleAfter",30,1800320L);
                Tick(f,1800350);Tick(f,1800360,Keys.F1);
                Check(Get<long?>(f,"startedAt")==1800320 && Get<StopSchedule>(f,"schedule").Armed,
                    "Adding ordinary keys to a sequence does not restart its clock");
                Call(f,"RefreshTrayMenu",1800360L);
                stop.PerformClick();
                Check(f.TaskbarState==0 && !Get<StopSchedule>(f,"schedule").Armed && warnings==0,
                    "A manual tray stop cancels its schedule without an error notification");
                Tick(f,1800370);Tick(f,1800400,Keys.F5);
                Call(f,"ScheduleAfter",15,1800400L);
                Tick(f,1800410);Tick(f,1800420,Keys.F5);
                Check(!Get<StopSchedule>(f,"schedule").Armed && !Get<long?>(f,"startedAt").HasValue,
                    "Switching off the final sequence clears the one-shot timer");
                Call(f,"ScheduleAfter",15,1800500L);
                Call(f,"EndTestSession");
                Check(Get<int>(f,"pendingMinutes")==0 && !Get<StopSchedule>(f,"schedule").Armed,
                    "A timer chosen in the idle key test cannot follow a game after the test ends");
            }
        }
        static void AboutLinks()
        {
            var opened=new System.Collections.Generic.List<string>();
            using(var view=new AboutForm(opened.Add)){
                var labels=view.Controls.OfType<Label>().Select(l=>l.Text).ToArray();
                var links=view.Controls.OfType<LinkLabel>().ToArray();
                var product=System.Diagnostics.FileVersionInfo.GetVersionInfo(Application.ExecutablePath);
                Check(labels.Contains("버전 "+product.ProductVersion) && product.LegalCopyright=="© 2026–2027 Extreme-Diablo" &&
                    labels.Contains(product.LegalCopyright),
                    "About shows the running version and copyright from the executable");
                Check(links.Length==2 && labels.Contains("extreame.diablo@proton.me") &&
                    labels.Contains("github.com/Extreme-Diablo/KeyWindow") && opened.Count==0,
                    "About displays the published contact details without launching other applications");
                foreach(var link in links)
                    typeof(LinkLabel).GetMethod("OnLinkClicked",Private).Invoke(link,
                        new object[]{new LinkLabelLinkClickedEventArgs(link.Links[0])});
                Check(opened.Count==2 && opened.Contains("mailto:extreame.diablo@proton.me") &&
                    opened.Contains("https://github.com/Extreme-Diablo/KeyWindow"),
                    "Each explicit About link click requests its own fixed destination");
            }
        }
        static void MinimizedTools()
        {
            using(var receiver=new ReceiverForm())
            using(var form=new MainForm()){
                form.Display(TestProfiles.WithRules(),null);
                Bind(form,Target.ForTest(receiver.Handle));
                Call(form,"BuildTrayMenu");
                var schedule=Get<StopSchedule>(form,"schedule");
                var menu=Get<ContextMenuStrip>(form,"trayMenu");
                var diagnostics=menu.Items.OfType<ToolStripMenuItem>().Single(i=>i.Text=="실행 상태 진단");
                var scheduleItem=Get<ToolStripMenuItem>(form,"scheduleItem");
                var time=scheduleItem.DropDownItems.OfType<ToolStripMenuItem>().Single(i=>i.Text.StartsWith("시각 지정"));
                var town=Get<ToolStripMenuItem>(form,"returnItem");
                var front=Target.GetForegroundWindow();
                diagnostics.PerformClick();
                var original=Get<DiagnosticsForm>(form,"diagnostics");
                Check(Switchable(original) && Target.GetForegroundWindow()==front,
                    "Diagnostics open as an independent Alt+Tab window without taking focus");
                form.WindowState=FormWindowState.Minimized;
                Tick(form,0);Tick(form,20,Keys.F1);
                var engine=Get<Engine>(form,"engine");
                Call(form,"RefreshTrayMenu",30L);
                Func<bool> minimized=()=>form.WindowState==FormWindowState.Minimized && !form.Visible &&
                    form.Enabled && Target.GetForegroundWindow()==front;
                Check(minimized(),"Start with a private minimized helper");
                var aboutItem=menu.Items.OfType<ToolStripMenuItem>().Single(i=>i.Text=="프로그램 정보");
                aboutItem.PerformClick();
                var about=Get<AboutForm>(form,"about");
                aboutItem.PerformClick();
                Check(about==Get<AboutForm>(form,"about") && Switchable(about) && minimized() &&
                    !about.Modal && engine.FourHeld,"About opens once without activating or interrupting input");
                bool dark=Surface.Dark;
                form.SetStylePreference(dark ? AppStyle.Light : AppStyle.Dark,null);
                Check(about.BackColor==Surface.Back.Value && about.Controls.OfType<LinkLabel>()
                    .All(l=>l.LinkColor==Surface.Accent.Value),"About and its links follow a live theme change");
                form.SetStylePreference(dark ? AppStyle.Dark : AppStyle.Light,null);
                about.CancelButton.PerformClick();
                Check(about.IsDisposed && Get<AboutForm>(form,"about")==null && minimized() && engine.FourHeld,
                    "Closing About leaves the minimized helper and running input alone");
                aboutItem.PerformClick();
                about=Get<AboutForm>(form,"about");
                Check(Switchable(about) && minimized(),"About can reopen after dismissal");
                diagnostics.PerformClick();
                var panel=Get<DiagnosticsForm>(form,"diagnostics");
                diagnostics.PerformClick();
                Check(original==panel && panel==Get<DiagnosticsForm>(form,"diagnostics") && Switchable(panel) && minimized(),
                    "Minimizing the helper preserves the same independently selectable diagnostics window");
                var test=menu.Items.OfType<ToolStripMenuItem>().Single(i=>i.Text=="화면 인식 테스트");
                test.PerformClick();
                var preview=Get<HudPreview>(form,"trayPreview");
                var view=preview.Window;
                test.PerformClick();
                Check(view==preview.Window && Switchable(view) && minimized() &&
                    view.Controls["HudSave"].Text=="상태저장" && Get<HudSettingsDialog>(form,"hudEditor")==null &&
                    preview.CurrentStatus=="연결된 게임 창이 없습니다." && engine.FourHeld,
                    "Direct tray preview opens once during input without showing settings or restoring the helper");
                var settings=Get<ToolStripMenuItem>(form,"hudItem");
                Check(settings.Enabled,"Screen settings are available in the tray during input");
                settings.PerformClick();
                var hud=Get<HudSettingsDialog>(form,"hudEditor");
                hud.StartPreview();
                Check(hud.Preview.Window==view && hud.Preview==preview && minimized(),
                    "Settings reuse a preview opened from the tray");
                hud.CancelButton.PerformClick();
                Check(view.Visible && !view.IsDisposed && minimized(),"Closing settings keeps an independent tray preview");
                view.Close();
                Check(preview.Window==null && preview.CurrentStatus==null,"Closing the tray preview clears its status");
                settings.PerformClick();
                hud=Get<HudSettingsDialog>(form,"hudEditor");
                test.PerformClick();
                view=hud.Preview.Window;
                test.PerformClick();
                Check(view==hud.Preview.Window && Switchable(view) && preview.Window==null && minimized(),
                    "A preview opened from settings is also a separate Alt+Tab window reused by the tray");
                Call(form,"RefreshTrayMenu",40L);
                settings.PerformClick();
                Check(Switchable(hud) && !hud.Modal && minimized() &&
                    hud==Get<HudSettingsDialog>(form,"hudEditor") && Get<TrayEditor>(form,"scheduleEditor")==null &&
                    scheduleItem.Enabled && Get<ToolStripMenuItem>(form,"stopItem").Enabled && engine.FourHeld,
                    "Repeated screen settings requests share one window and leave scheduling and stop available");
                time.PerformClick();
                var editor=Get<StopTimeDialog>(form,"scheduleEditor");
                Call(form,"RefreshTrayMenu",60L);
                Check(Switchable(editor) && !editor.Modal && !scheduleItem.Enabled && hud.Visible &&
                    Get<ToolStripMenuItem>(form,"stopItem").Enabled && minimized(),
                    "The time picker opens alongside screen settings and leaves stop available");
                int count=engine.Count;
                Tick(form,100);Tick(form,700);Tick(form,780);
                Check(engine.Count>count && engine.FourHeld,"The receiver keeps running during tray editing");
                editor.CancelButton.PerformClick();
                Check(editor.IsDisposed && !schedule.Armed && minimized(),"Cancelling the time leaves the helper minimized");
                Call(form,"RefreshTrayMenu",800L);
                time.PerformClick();
                editor=Get<StopTimeDialog>(form,"scheduleEditor");
                editor.AcceptButton.PerformClick();
                Check(editor.IsDisposed && schedule.Armed && minimized(),"Confirming a local time applies the schedule without restoring the helper");
                Call(form,"RefreshTrayMenu",900L);
                town.PerformClick();
                var key=Get<ReturnKeyDialog>(form,"scheduleEditor");
                Check(Switchable(key) && !key.Modal && minimized(),"The return-key editor opens independently for Alt+Tab");
                key.Controls.OfType<KeyField>().Single().Value=Keys.F9;
                key.AcceptButton.PerformClick();
                Check(key.IsDisposed && Get<Keys>(form,"returnKey")==Keys.F9 && minimized(),"The return-key choice survives independent close");
                Call(form,"RefreshTrayMenu",950L);
                town.PerformClick();
                key=Get<ReturnKeyDialog>(form,"scheduleEditor");
                key.Controls.OfType<KeyField>().Single().Value=Keys.F8;
                key.Close();
                Check(Get<TrayEditor>(form,"scheduleEditor")==null && Get<Keys>(form,"returnKey")==Keys.F9 &&
                    minimized(),"Closing the editor discards unsaved changes and clears the pending editor");
                Call(form,"RefreshTrayMenu",1000L);
                time.PerformClick();
                editor=Get<StopTimeDialog>(form,"scheduleEditor");
                Tick(form,1010,Keys.F2);
                Check(!engine.Running && !engine.FourHeld && !schedule.Armed && minimized(),
                    "F2 stops input without dismissing the independent tray windows");
                Tick(form,1020);Tick(form,1040,Keys.F1);
                engine=Get<Engine>(form,"engine");
                Call(form,"RefreshTrayMenu",1050L);
                Check(engine.FourHeld && hud.Visible && editor.Visible && minimized(),
                    "F1 can start again with the detached settings and time picker open");
                Get<ToolStripMenuItem>(form,"stopItem").PerformClick();
                Check(!engine.Running && !engine.FourHeld && hud.Visible && editor.Visible && minimized(),
                    "Tray stop still reaches the running input while screen settings are open");
                form.Dispose();
                Check(hud.IsDisposed && editor.IsDisposed && panel.IsDisposed && view.IsDisposed && about.IsDisposed,
                    "Closing the helper disposes detached tray windows and the preview");
            }
        }
        static void Problems()
        {
            using(var r=new ReceiverForm())
            using(var f=new MainForm()){
                var demo=Target.ForTest(r.Handle);
                var ctor=typeof(Target).GetConstructor(Private,null,
                    new[]{typeof(IntPtr),typeof(uint),typeof(bool),typeof(string)},null);
                var target=(Target)ctor.Invoke(new object[]{r.Handle,demo.Pid,false,r.Text});
                f.Display(TestProfiles.WithRules(),null);
                Bind(f,target);
                int warnings=0;
                string title=null;
                f.ProblemReported+=(t,message)=>{warnings++;title=t;};
                Tick(f,0);Tick(f,10,Keys.F1);
                r.Text="changed";
                Tick(f,20);
                Check(warnings==1 && title=="입력 중지" && Get<Engine>(f,"engine")==null &&
                    Get<Target>(f,"target")==target,"Abnormal stops report a warning and retain a live window");
                r.Text=target.Name;
                Call(f,"Fail",new InvalidOperationException("창 위치 복구 실패"));
                Check(warnings==2 && title=="게임 창 복구 실패","Restore failures use a dedicated notification");
                r.Dispose();
                Tick(f,500);Tick(f,800);
                Check(warnings==3 && title=="게임 창 종료" && Get<Target>(f,"target")==null,
                    "An idle window disappears with a single notification");
            }
        }
        [STAThread] public static int Main()
        {
            try{
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Commands();
                AboutLinks();
                MinimizedTools();
                Problems();
                return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}
