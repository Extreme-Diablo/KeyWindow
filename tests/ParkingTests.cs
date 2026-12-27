using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace KeyWindow
{
    internal static class ParkingTests
    {
        const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window,uint flags);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window,int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr window,int index,int style);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window,int msg,IntPtr wp,IntPtr lp);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window,int command);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window,uint command);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int w,int h,uint flags);

        // A real captioned window is needed to check positions. Never activate it or
        // let it receive clicks, even when it covers another window during a test.
        sealed class PrivateGame : Form
        {
            internal bool ReceivedFocus;
            internal int Presses;
            internal int Activations,FourDowns,FourUps,AcceptedFours,AcceptedRepeats;
            bool accepting;
            internal PrivateGame()
            {
                Text="KeyWindow private positioning test";
                ShowInTaskbar=false;
                Opacity=0;
                StartPosition=FormStartPosition.Manual;
                var area=Screen.PrimaryScreen.WorkingArea;
                Bounds=new Rectangle(area.Left+24,area.Top+32,360,240);
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get {
                    var p=base.CreateParams;
                    p.ExStyle|=0x08000020; // WS_EX_NOACTIVATE | WS_EX_TRANSPARENT
                    return p;
                }
            }
            protected override void WndProc(ref Message m)
            {
                if(m.Msg==7)ReceivedFocus=true;
                // Model a game that loses skill input on minimize. A background
                // activation must arrive after restoration before keys count again.
                if(m.Msg==5 && m.WParam.ToInt64()==1)accepting=false; // WM_SIZE, SIZE_MINIMIZED
                if(m.Msg==6){
                    accepting=(m.WParam.ToInt64()&0xffff)==1 && !IsIconic(m.HWnd);
                    if(accepting)Activations++;
                }
                if(m.Msg==0x100){
                    Presses++;
                    bool accepted=accepting && !IsIconic(m.HWnd);
                    if(m.WParam.ToInt64()==(int)Keys.D4){
                        FourDowns++;
                        if(accepted)AcceptedFours++;
                    }else if(accepted)AcceptedRepeats++;
                }
                if(m.Msg==0x101 && m.WParam.ToInt64()==(int)Keys.D4)FourUps++;
                // The engine sends WM_ACTIVATE to the target. Do not let the
                // default window procedure turn that message into a focus change.
                if(m.Msg==6 || m.Msg==0x100 || m.Msg==0x101){m.Result=IntPtr.Zero;return;}
                base.WndProc(ref m);
            }
        }

        static void Check(bool ok,string description)
        {
            if(!ok)throw new Exception(description);
            Console.WriteLine("PASS "+description);
        }
        static T Field<T>(MainForm f,string name)
        {
            return (T)typeof(MainForm).GetField(name,Private).GetValue(f);
        }
        static void Bind(MainForm f,Target target)
        {
            if(f.Handle==IntPtr.Zero || f.Visible)throw new Exception("Expected a hidden helper");
            f.Display(TestProfiles.WithRules(),null);
            typeof(MainForm).GetField("target",Private).SetValue(f,target);
            typeof(MainForm).GetMethod("UpdateView",Private).Invoke(f,null);
        }
        static Target GameTarget(PrivateGame game)
        {
            var demo=Target.ForTest(game.Handle);
            var ctor=typeof(Target).GetConstructor(Private,null,
                new[]{typeof(IntPtr),typeof(uint),typeof(bool),typeof(string)},null);
            var target=(Target)ctor.Invoke(new object[]{game.Handle,demo.Pid,false,game.Text});
            typeof(Target).GetProperty("IsGame").GetSetMethod(true).Invoke(target,new object[]{true});
            return target;
        }
        static void Click(Button button)
        {
            if(!button.Enabled)throw new Exception("Disabled button "+button.Text);
            typeof(Button).GetMethod("OnClick",Private).Invoke(button,new object[]{EventArgs.Empty});
            Application.DoEvents();
        }
        static void Sample(MainForm f,long now,bool foreground)
        {
            f.SampleControls(foreground,k=>false,now);
            Application.DoEvents();
        }
        static bool Outside(PrivateGame game)
        {
            if(!game.Visible || !IsWindowVisible(game.Handle) || IsIconic(game.Handle) || game.ReceivedFocus)
                throw new Exception("The private window was hidden, minimized or focused");
            return MonitorFromWindow(game.Handle,0)==IntPtr.Zero;
        }

        static void DirectPlayDisplay(GameDisplay mode)
        {
            using(var game=new PrivateGame())
            using(var f=new MainForm()){
                Field<Timer>(f,"timer").Stop();
                if(mode==GameDisplay.FullScreen)game.FormBorderStyle=FormBorderStyle.None;
                game.Show();
                Application.DoEvents();
                var target=GameTarget(game);
                var original=GetWindowLong(game.Handle,-16);
                // A private maximized window style exercises IsZoomed without bringing
                // a window to the foreground or covering the user's desktop.
                if(mode==GameDisplay.Maximized)SetWindowLong(game.Handle,-16,original|0x01000000);
                try{
                    Bind(f,target);
                    var auto=Field<CheckBox>(f,"autoPark");
                    var run=Field<Button>(f,"run");
                    var toggle=Field<Button>(f,"parkToggle");
                    var home=game.Bounds;
                    auto.Checked=true;
                    Check(AimSession.DetectDisplay(target)==mode,"Recognize private game display "+mode);
                    Click(run);
                    var engine=Field<Engine>(f,"engine");
                    Sample(f,1000,false);
                    Sample(f,3000,false);
                    Check(engine.ForegroundOnly && engine.FocusPaused && engine.Running &&
                        Field<AimSession>(f,"aim")==null && f.TaskbarState==8 &&
                        Field<Label>(f,"meter").Text.Contains("게임 복귀 대기"),
                        "Inactive direct-play start waits for focus without a cursor anchor in "+mode);
                    Check(!auto.Enabled && auto.Checked && !toggle.Enabled && !Outside(game) &&
                        game.Bounds==home && game.Activations==0 && game.Presses==0,
                        "No activation, keystrokes or automatic parking during focus pause in "+mode);
                    Check(!f.RecaptureAim(Keys.F1,t=>AimSession.FromPoint(t,new Point(10,20),game.ClientSize)),
                        "A running direct-play session ignores re-aim in "+mode);
                    Click(run);
                    Check(!engine.Running && f.TaskbarState==0 && auto.Enabled && auto.Checked,
                        "Stopping direct play keeps the saved automatic minimize preference in "+mode);
                }finally{
                    if(mode==GameDisplay.Maximized)SetWindowLong(game.Handle,-16,original);
                }
            }
        }

        static void Run()
        {
            using(var game=new PrivateGame())
            using(var f=new MainForm())
            {
                Field<Timer>(f,"timer").Stop();
                var toggle=Field<Button>(f,"parkToggle");
                var automatic=Field<CheckBox>(f,"autoPark");
                var run=Field<Button>(f,"run");
                Check(!toggle.Enabled,"No game window is movable before binding");
                game.Show();
                Application.DoEvents();
                Rectangle home=game.Bounds;
                var demo=Target.ForTest(game.Handle);
                Bind(f,demo);
                automatic.Checked=true;
                Click(run);
                Sample(f,1000,false);
                Check(!toggle.Enabled && !Outside(game) && game.Bounds==home,"A test target is never parked");
                Click(run);
                automatic.Checked=false;

                var target=GameTarget(game);
                Bind(f,target);
                Check(AimSession.DetectDisplay(target)==GameDisplay.Windowed,
                    "A normal captioned window retains the background input path");
                var mode=Field<Choice>(f,"parkMode");
                Check(mode.SelectedIndex==0 && mode.Enabled,"Off-screen positioning is the default mode");
                Click(toggle);
                Check(Outside(game) && toggle.Text=="복구" && !mode.Enabled,
                    "Manual minimization moves the idle game outside all monitors and locks the mode");
                Click(toggle);
                Check(!Outside(game) && game.Bounds==home && toggle.Text=="최소화" && mode.Enabled,
                    "Manual recovery restores the idle game exactly and unlocks the mode");

                // Change the home position after the first parking cycle.
                game.Left+=18;
                home=game.Bounds;
                automatic.Checked=true;
                Click(run);
                Sample(f,2000,false);
                Sample(f,2300,false);
                var engine=Field<Engine>(f,"engine");
                Check(Outside(game) && automatic.Enabled && toggle.Enabled && toggle.Text=="복구",
                    "Automatic parking leaves both controls usable while running");
                int first=game.Presses;
                for(int i=1;i<=20;i++)Sample(f,2300+i*100,false);
                Check(Outside(game) && game.Presses>first && engine.Running && engine.FourHeld,
                    "Repeated input and held keys continue off screen");
                Click(toggle);
                Sample(f,4500,false);
                Sample(f,5000,false);
                Check(!Outside(game) && game.Bounds==home && automatic.Checked && engine.Running,
                    "Manual recovery persists for this background interval without stopping input");
                Sample(f,5100,true);
                Sample(f,5200,false);
                Sample(f,5500,false);
                Check(Outside(game),"A fresh background transition re-arms automatic parking");
                Sample(f,5600,true);
                Check(!Outside(game) && game.Bounds==home && engine.Running,"Returning to the game restores the latest position");
                Sample(f,5700,false);
                Sample(f,6000,false);
                Check(Outside(game),"The next switch parks the game again");
                automatic.Checked=false;
                Sample(f,6100,false);
                Check(!Outside(game) && game.Bounds==home && engine.Running,"Disabling automatic parking restores the running game");
                Click(toggle);
                Sample(f,6200,false);
                Check(Outside(game) && engine.Running,"Manual parking works with automatic parking off");
                Click(run);
                Check(!Outside(game) && game.Bounds==home && !engine.Running && !engine.FourHeld,
                    "Stopping restores the window and releases held input");
                Click(toggle);
                Check(Outside(game),"Idle window parked before helper exit");
                f.Close();
                Check(!Outside(game) && game.Bounds==home && !target.Foreground,"Closing the helper restores an idle parked game without focus");
            }
        }
        static void WaitForAim()
        {
            using(var game=new PrivateGame())
            using(var f=new MainForm())
            {
                Field<Timer>(f,"timer").Stop();
                game.Show();
                Application.DoEvents();
                var target=GameTarget(game);
                Bind(f,target);
                var home=game.Bounds;
                var toggle=Field<Button>(f,"parkToggle");
                Field<CheckBox>(f,"autoPark").Checked=true;
                Click(Field<Button>(f,"run"));
                var aim=AimSession.FromPoint(target,new Point(1830,1030),new Size(1920,1080));
                typeof(MainForm).GetField("aim",Private).SetValue(f,aim);
                Sample(f,1000,false);
                Check(!Outside(game) && game.Bounds==home && !aim.Delivered && !toggle.Enabled,
                    "Neither manual nor automatic parking can interrupt a pending aim transfer");
                // Complete the transfer independently of the physical cursor and foreground app.
                var schedule=(AimSchedule)typeof(AimSession).GetField("schedule",Private).GetValue(aim);
                schedule.Delivered();
                typeof(AimSession).GetProperty("Updates").GetSetMethod(true).Invoke(aim,new object[]{128});
                Sample(f,1250,false);
                Sample(f,1400,false);
                Check(Outside(game) && !aim.Waiting && toggle.Text=="복구" && toggle.Enabled,
                    "Parking after aim delivery leaves the input engine unblocked");
                var meter=Field<Label>(f,"meter");
                foreach(bool edited in new[]{false,true}){
                    typeof(MainForm).GetField("dirty",Private).SetValue(f,edited);
                    typeof(MainForm).GetMethod("UpdateView",Private).Invoke(f,null);
                    Check(meter.Text.Contains("화면 밖 이동") && meter.Text.Contains("시작 좌표 (1830, 1030)") &&
                        meter.Text.Contains("좌표 전달 128회") && TextRenderer.MeasureText(meter.Text,meter.Font).Width<=meter.Width,
                        "The parked status fits the full aim count with unsaved changes = "+edited);
                }
                typeof(MainForm).GetMethod("Fail",Private).Invoke(f,new object[]{new InvalidOperationException("test")});
                Check(!Outside(game) && game.Bounds==home && Field<Target>(f,"target")==target,
                    "A transient error restores the parked game and keeps its binding");
            }
        }
        static void MinimizeWhileAiming()
        {
            using(var game=new PrivateGame())
            using(var f=new MainForm())
            {
                Field<Timer>(f,"timer").Stop();
                game.Show();
                Application.DoEvents();
                var target=GameTarget(game);
                Bind(f,target);
                var home=game.Bounds;
                var toggle=Field<Button>(f,"parkToggle");
                var run=Field<Button>(f,"run");
                Field<CheckBox>(f,"autoPark").Checked=false;
                Click(run);
                var engine=Field<Engine>(f,"engine");
                var aim=AimSession.FromPoint(target,new Point(120,70),game.ClientSize);
                typeof(MainForm).GetField("aim",Private).SetValue(f,aim);
                Sample(f,1000,false);
                Check(aim.Waiting && !toggle.Enabled,"Aim is settling before Windows minimizes the game");
                ShowWindow(game.Handle,7);
                Sample(f,1020,true); // IsIconic can change before the foreground sample
                Check(IsIconic(game.Handle) && engine.Running && toggle.Text=="복구",
                    "Minimization wins over a stale foreground sample");
                int first=game.Presses;
                for(int i=1;i<=10;i++)Sample(f,1020+i*100,false);
                Check(engine.Running && engine.FourHeld && game.Presses>first && aim.Updates==0 &&
                    IsIconic(game.Handle) && Field<Label>(f,"meter").Text.Contains("실제 최소화"),
                    "Pending aim never blocks keys or counts a transfer while genuinely minimized");
                ShowWindow(game.Handle,4);
                Sample(f,2100,false);
                Check(engine.Running && !Outside(game) && game.Bounds==home && toggle.Text=="최소화" &&
                    Field<Choice>(f,"parkMode").SelectedIndex==0,
                    "Windows recovery preserves the off-screen preference and original bounds");
                var schedule=(AimSchedule)typeof(AimSession).GetField("schedule",Private).GetValue(aim);
                schedule.Delivered();
                Sample(f,2400,false);
                Check(aim.Delivered && engine.FourHeld && !engine.RestorePending,
                    "Restoration resumes held keys after the guard interval");
                ShowWindow(game.Handle,7);
                Sample(f,2500,false);
                int before=game.Activations;
                Click(toggle);
                Sample(f,2600,false);
                Check(!aim.Delivered && aim.Waiting && engine.RestorePending && !engine.FourHeld &&
                    game.Activations==before && aim.Status.Contains("(120, 70)"),
                    "A native restore invalidates a completed delivery without losing the F1 point");
                schedule.Delivered();
                Sample(f,2800,false);
                Check(aim.Delivered && !engine.RestorePending && engine.FourHeld && game.Activations==before+1,
                    "Only the restored window receives a fresh activation before rearming the hold");
                Click(run);
            }
        }
        static void RealMinimize()
        {
            using(var game=new PrivateGame())
            using(var f=new MainForm())
            {
                Field<Timer>(f,"timer").Stop();
                game.Show();
                Application.DoEvents();
                var target=GameTarget(game);
                Bind(f,target);
                var home=game.Bounds;
                var mode=Field<Choice>(f,"parkMode");
                var toggle=Field<Button>(f,"parkToggle");
                var run=Field<Button>(f,"run");
                mode.SelectedIndex=1;
                Field<CheckBox>(f,"autoPark").Checked=true;
                Click(run);
                Sample(f,1000,false);
                Sample(f,1300,false);
                var engine=Field<Engine>(f,"engine");
                Check(IsIconic(game.Handle) && IsWindowVisible(game.Handle) && !game.ReceivedFocus &&
                    !target.Foreground && !mode.Enabled && toggle.Text=="복구",
                    "Real minimization leaves the game iconic without activating it and locks the mode");
                int first=game.Presses;
                for(int i=1;i<=20;i++)Sample(f,1300+i*100,false);
                Check(IsIconic(game.Handle) && game.Presses>first && engine.Running && engine.FourHeld,
                    "The receiver keeps getting keys and the hold survives real minimization");
                Click(toggle);
                Sample(f,3500,false);
                Check(!Outside(game) && game.Bounds==home && !target.Foreground && engine.Running &&
                    toggle.Text=="최소화" && mode.Enabled && mode.SelectedIndex==1,
                    "Manual recovery restores the real minimized window without focus or an immediate repeat");
                game.Top+=14;
                home=game.Bounds;
                Click(toggle);
                Sample(f,3700,false);
                Check(IsIconic(game.Handle) && !game.ReceivedFocus && !mode.Enabled && engine.Running,
                    "The manual button also uses the selected real minimization mode");
                Click(run);
                Check(!Outside(game) && game.Bounds==home && !target.Foreground && mode.Enabled &&
                    !engine.Running && !engine.FourHeld && toggle.Text=="최소화",
                    "Stopping real minimization restores the latest bounds, unlocks the mode and releases input");
                Click(run);
                engine=Field<Engine>(f,"engine");
                Sample(f,4000,false);
                Check(IsIconic(game.Handle),"A new run can minimize the window again");
                ShowWindow(game.Handle,4); // SW_SHOWNOACTIVATE, as if restored outside the helper
                Sample(f,4100,false);
                Sample(f,4300,false);
                Check(!Outside(game) && game.Bounds==home && !Field<AimSession.Parking>(f,"parking").Parked &&
                    engine.Running && toggle.Text=="최소화","External recovery is respected until the next switch");
                Field<CheckBox>(f,"autoPark").Checked=false;
                ShowWindow(game.Handle,7); // SW_SHOWMINNOACTIVE
                Sample(f,4500,false);
                Sample(f,4900,false);
                Check(IsIconic(game.Handle) && engine.Running && toggle.Text=="복구" && !game.ReceivedFocus,
                    "With automation off, a Windows minimize after external recovery still keeps input running");
                Click(run);
                Check(!Outside(game) && game.Bounds==home && !engine.Running && !engine.FourHeld,
                    "Stopping restores a manually minimized game when automatic minimization is disabled");
            }
        }
        static void WindowsMinimizeAfterReturn(bool native,bool automatic)
        {
            using(var game=new PrivateGame())
            using(var f=new MainForm())
            {
                Field<Timer>(f,"timer").Stop();
                game.Show();
                Application.DoEvents();
                var target=GameTarget(game);
                Bind(f,target);
                var mode=Field<Choice>(f,"parkMode");
                var toggle=Field<Button>(f,"parkToggle");
                var run=Field<Button>(f,"run");
                mode.SelectedIndex=native ? 1 : 0;
                string method=native ? "real minimization" : "off-screen positioning";
                method+=automatic ? " (automatic on)" : " (automatic off)";
                Field<CheckBox>(f,"autoPark").Checked=automatic;
                var home=game.Bounds;

                ShowWindow(game.Handle,7); // SW_SHOWMINNOACTIVE
                Sample(f,200,false);
                Sample(f,600,false);
                Check(IsIconic(game.Handle) && !Field<AimSession.Parking>(f,"parking").Parked && !game.ReceivedFocus &&
                    !mode.Enabled && toggle.Enabled && toggle.Text=="복구","Idle toggle detects a Windows minimize with "+method);
                ShowWindow(game.Handle,4); // SW_SHOWNOACTIVATE
                Sample(f,650,false);
                Check(mode.Enabled && toggle.Text=="최소화" && game.Bounds==home,
                    "Idle toggle detects external recovery without a focus change with "+method);
                ShowWindow(game.Handle,7);
                Click(toggle); // Minimized since the previous sample
                Check(!Outside(game) && game.Bounds==home && toggle.Text=="최소화",
                    "Click reads a new Windows minimize even before the next sample with "+method);
                ShowWindow(game.Handle,7);
                Sample(f,700,false);
                Click(toggle);
                Check(!Outside(game) && game.Bounds==home && toggle.Text=="최소화" && mode.Enabled,
                    "Idle recovery restores the latest actual Windows state with "+method);
                Sample(f,800,true);
                Click(run);
                var engine=Field<Engine>(f,"engine");
                Sample(f,1000,false);
                Sample(f,1400,false);
                if(automatic)
                    Check((native ? IsIconic(game.Handle) : Outside(game)) && toggle.Text=="복구",
                        "Automatic background transition first uses "+method);
                else
                    Check(!Outside(game) && game.Bounds==home && engine.Running && mode.Enabled && toggle.Text=="최소화",
                        "A focus change alone leaves the running game visible with "+method);
                if(IsIconic(game.Handle))ShowWindow(game.Handle,4);
                Sample(f,1600,true);
                Check(!Outside(game) && game.Bounds==home && engine.Running && toggle.Text=="최소화",
                    "Game activation restores the window after "+method);

                // The user moves the restored game and clicks its own minimize button.
                game.Left+=20;
                home=game.Bounds;
                Sample(f,1800,true);
                ShowWindow(game.Handle,7);
                Check(IsIconic(game.Handle),"Windows minimizes the reactivated game before "+method);
                Sample(f,2000,false);
                int first=game.Presses;
                bool stayedIconic=IsIconic(game.Handle);
                for(int i=1;i<=10;i++){
                    Sample(f,2000+i*200,false);
                    stayedIconic&=IsIconic(game.Handle);
                }
                Check(stayedIconic && !game.ReceivedFocus && IsWindowVisible(game.Handle) &&
                    toggle.Enabled && toggle.Text=="복구" && !mode.Enabled && Field<Label>(f,"meter").Text.Contains("실제 최소화"),
                    "Windows minimize stays native and reports the actual method with "+method);
                Check(engine.Running && engine.FourHeld && game.Presses>first && Field<CheckBox>(f,"autoPark").Checked==automatic,
                    "Windows minimize preserves repeated input and held keys with "+method);
                Click(toggle);
                Sample(f,4200,false);
                Sample(f,4600,false);
                Check(!Outside(game) && game.Bounds==home && engine.Running && mode.Enabled &&
                    mode.SelectedIndex==(native ? 1 : 0) && toggle.Text=="최소화",
                    "Manual recovery restores the latest bounds and preserves the configured mode with "+method);
                Click(run);
            }
        }
        static bool Above(IntPtr upper,IntPtr lower)
        {
            // Follow GW_HWNDNEXT through any unrelated windows between the two forms.
            for(int i=0;i<2048 && upper!=IntPtr.Zero;i++){
                upper=GetWindow(upper,2);
                if(upper==lower)return true;
            }
            return false;
        }
        static void MinimizeHelperWhileParked()
        {
            using(var game=new PrivateGame())
            using(var cover=new PrivateGame())
            using(var f=new MainForm())
            {
                Field<Timer>(f,"timer").Stop();
                cover.Show();
                game.Show();
                Application.DoEvents();
                Bind(f,GameTarget(game));
                var toggle=Field<Button>(f,"parkToggle");
                var home=game.Bounds;
                Click(Field<Button>(f,"run"));
                Sample(f,1000,false);
                var engine=Field<Engine>(f,"engine");
                // Reproduce the ordering after manual recovery without taking focus.
                Check(SetWindowPos(game.Handle,IntPtr.Zero,0,0,0,0,0x213) && Above(game.Handle,cover.Handle),
                    "The game starts above the other application before off-screen parking");
                var foreground=GetForegroundWindow();
                Click(toggle);
                var parking=Field<AimSession.Parking>(f,"parking");
                const int exStyle=-20,noActivate=0x08000000;
                int original=GetWindowLong(game.Handle,exStyle);
                Check(Outside(game) && (original&noActivate)!=0 && !parking.BeginHelperMinimize() &&
                    parking.EndHelperMinimize() && original==GetWindowLong(game.Handle,exStyle),
                    "A window already excluded from activation keeps its original style");

                // Only remove the no-activate bit on our transparent, already parked test window.
                // Model both the minimize notification and the following message loop turn.
                SetWindowLong(game.Handle,exStyle,original&~noActivate);
                Check((GetWindowLong(game.Handle,exStyle)&noActivate)==0,
                    "The parked test window is eligible for activation before helper minimization");
                typeof(MainForm).GetField("taskbarReady",Private).SetValue(f,true);
                SendMessage(f.Handle,5,new IntPtr(1),IntPtr.Zero); // WM_SIZE, SIZE_MINIMIZED
                Check((GetWindowLong(game.Handle,exStyle)&noActivate)!=0 && foreground==GetForegroundWindow() &&
                    Field<long>(f,"taskbarRefreshAt")>0,
                    "Minimizing the helper temporarily excludes the parked game and schedules a tab refresh");
                Application.DoEvents();
                Check(GetWindowLong(game.Handle,exStyle)==(original&~noActivate) && Outside(game) &&
                    Above(game.Handle,cover.Handle) && foreground==GetForegroundWindow(),
                    "The next message loop turn restores activation and preserves window order and focus");
                SetWindowLong(game.Handle,exStyle,original);
                int repeats=game.AcceptedRepeats;
                f.WindowState=FormWindowState.Minimized;
                for(int t=1100;t<=2600;t+=100)Sample(f,t,false);
                Check(!f.Visible && f.WindowState==FormWindowState.Minimized && Outside(game) &&
                    !cover.ReceivedFocus && toggle.Text=="복구",
                    "The game remains parked while the helper is minimized");
                Check(engine.Running && engine.FourHeld && game.AcceptedRepeats>repeats &&
                    game.AcceptedFours==1 && game.FourUps==0,
                    "A minimized helper continues repeats without releasing or duplicating the D4 hold");
                Sample(f,2700,true);
                Check(!Outside(game) && game.Bounds==home && engine.Running && toggle.Text=="최소화",
                    "Selecting the game restores its position even while the helper is minimized");
                Check(!parking.BeginHelperMinimize(),"A visible game is never excluded from activation");
                Click(Field<Button>(f,"run"));
                Check(Field<long>(f,"taskbarRefreshAt")==0 && f.TaskbarState==0,
                    "Stop cancels a queued taskbar refresh before it can repaint either button");
            }
        }
        static void RestoreAboveCover(bool windowsMinimize,bool running)
        {
            using(var game=new PrivateGame())
            using(var cover=new PrivateGame())
            using(var f=new MainForm())
            {
                Field<Timer>(f,"timer").Stop();
                game.Show();
                cover.Show();
                Application.DoEvents();
                Bind(f,GameTarget(game));
                var toggle=Field<Button>(f,"parkToggle");
                var run=Field<Button>(f,"run");
                var home=game.Bounds;
                string method=(windowsMinimize ? "Windows minimize" : "off-screen move")+(running ? " while running" : " while idle");
                if(running)Click(run);
                if(windowsMinimize)ShowWindow(game.Handle,7);
                else Click(toggle);
                Sample(f,1000,false);
                Sample(f,1300,false);
                // HWND_TOP without moving, resizing, activating or changing the owner order.
                Check(Field<Label>(f,"parkStatus").Text==(windowsMinimize ? "실제 최소화 상태" : "화면 밖 이동 상태"),
                    "The minimization panel reports the actual mode after "+method);
                Check((windowsMinimize ? IsIconic(game.Handle) : Outside(game)) && toggle.Text=="복구" &&
                    cover.Bounds==home && SetWindowPos(cover.Handle,IntPtr.Zero,0,0,0,0,0x213) &&
                    Above(cover.Handle,game.Handle),"A normal overlapping window is above the game after "+method);
                var foreground=GetForegroundWindow();
                Click(toggle);
                Check(!Outside(game) && game.Bounds==home && Above(game.Handle,cover.Handle) &&
                    Field<Label>(f,"parkStatus").Text=="" && Field<Choice>(f,"parkMode").SelectedIndex==0 &&
                    !cover.ReceivedFocus && foreground==GetForegroundWindow() && toggle.Text=="최소화",
                    "Manual recovery raises the game above the cover without taking focus after "+method);
                if(running)Click(run);
            }
        }
        static void NativeRestoreRearms(bool fromWindows)
        {
            using(var game=new PrivateGame())
            using(var f=new MainForm())
            {
                Field<Timer>(f,"timer").Stop();
                game.Show();
                Application.DoEvents();
                Bind(f,GameTarget(game));
                var toggle=Field<Button>(f,"parkToggle");
                Field<Choice>(f,"parkMode").SelectedIndex=fromWindows ? 0 : 1;
                string method=fromWindows ? "Windows minimize" : "helper native minimize";
                Click(Field<Button>(f,"run"));
                var engine=Field<Engine>(f,"engine");
                Sample(f,1000,false);
                Check(engine.FourHeld && game.AcceptedFours==1,"The private game accepts the initial hold before "+method);
                if(fromWindows)ShowWindow(game.Handle,7);
                else Click(toggle);
                Sample(f,1200,false);
                Sample(f,1500,false);
                Check(IsIconic(game.Handle) && toggle.Text=="복구" && engine.FourHeld,"Hold remains armed during "+method);
                int active=game.Activations,downs=game.FourDowns,ups=game.FourUps;
                int holds=game.AcceptedFours,repeats=game.AcceptedRepeats;
                var foreground=GetForegroundWindow();
                Click(toggle);
                for(int t=1600;t<=2500;t+=100)Sample(f,t,false);
                Check(!Outside(game) && GetForegroundWindow()==foreground && game.Activations==active+1 &&
                    game.AcceptedFours==holds+1 && game.AcceptedRepeats>repeats && engine.FourHeld,
                    "Manual recovery reactivates background skills and restores the D4 hold after "+method);
                repeats=game.AcceptedRepeats;
                for(int t=2600;t<=4000;t+=100)Sample(f,t,false);
                Check(engine.Running && game.AcceptedRepeats>repeats && game.Activations==active+1 &&
                    game.FourUps==ups+1 && game.FourDowns==downs+1 && !game.ReceivedFocus,
                    "Stable background ticks never duplicate activation or D4 release and re-press after "+method);
            }
        }
        static void InterruptedAim()
        {
            using(var game=new PrivateGame())
            using(var f=new MainForm())
            {
                Field<Timer>(f,"timer").Stop();
                game.Show();
                Application.DoEvents();
                var target=GameTarget(game);
                Bind(f,target);
                var home=game.Bounds;
                Field<CheckBox>(f,"autoPark").Checked=true;
                var run=Field<Button>(f,"run");
                Click(run);
                var engine=Field<Engine>(f,"engine");
                var aim=AimSession.FromPoint(target,new Point(60,30),game.ClientSize);
                typeof(MainForm).GetField("aim",Private).SetValue(f,aim);
                typeof(AimSession).GetField("sent",Private).SetValue(aim,2);
                typeof(AimSession).GetMethod("PointFailed",Private).Invoke(aim,new object[]{1000L,151L,1460,engine});
                var retry=(DeliveryRetry)typeof(AimSession).GetField("pointRetry",Private).GetValue(aim);
                Sample(f,1100,false);
                Check(engine.Running && !retry.Ready(1100) && retry.Count==1 && !aim.Delivered && aim.Updates==0 &&
                    (int)typeof(AimSession).GetField("sent",Private).GetValue(aim)==0 && !Outside(game) && game.Bounds==home,
                    "A partial coordinate timeout keeps the run and never counts or parks a failed transfer");
                Click(run);
                int count=game.Presses;
                Sample(f,4000,false);
                Check(!engine.Running && !engine.FourHeld && game.Presses==count && !Outside(game) &&
                    Field<Target>(f,"target")==target && Field<AimSession>(f,"aim")==null,
                    "Stop during backoff cancels delivery, releases input and keeps the target");
            }
        }
        static void RecaptureAim()
        {
            using(var game=new PrivateGame())
            using(var f=new MainForm()){
                Field<Timer>(f,"timer").Stop();
                game.Show();
                Application.DoEvents();
                var target=GameTarget(game);
                Bind(f,target);
                var home=game.Bounds;
                var profile=Field<Profile>(f,"profile");
                profile.MinPress=profile.MaxPress=20;
                profile.ExtraStarts.Add(Keys.F8);
                var run=Field<Button>(f,"run");
                Click(run);
                var engine=Field<Engine>(f,"engine");
                var sequence=new KeySequence{Slot=1,Trigger=Keys.F5,Steps={
                    new SequenceStep{Key=Keys.A,WaitMs=100},new SequenceStep{Key=Keys.B,WaitMs=100}}};
                engine.StartSequence(sequence,1000);
                engine.Tick(1000,false);
                engine.Tick(1020,false);
                var progress=engine.Progress(sequence,1050).Value;
                int count=engine.Count;
                Check(Field<AimSession>(f,"aim")==null && engine.FourHeld && progress.RemainingMs==70 &&
                    f.RecaptureAim(Keys.F1,t=>AimSession.FromPoint(t,new Point(10,20),game.ClientSize)),
                    "A start key can add aim after a button start without restarting");
                var first=Field<AimSession>(f,"aim");
                typeof(AimSession).GetProperty("Updates").GetSetMethod(true).Invoke(first,new object[]{7});
                ((AimSchedule)typeof(AimSession).GetField("schedule",Private).GetValue(first)).Delivered();
                Check(!f.RecaptureAim(Keys.F1,AimSession.Capture) &&
                    !f.RecaptureAim(Keys.F1,t=>AimSession.FromPoint(t,new Point(-1,20),game.ClientSize)) &&
                    !f.RecaptureAim(Keys.F1,t=>{throw new InvalidOperationException("unavailable");}) &&
                    Field<AimSession>(f,"aim")==first && first.Delivered && first.Updates==7 && engine.Running,
                    "Inactive, outside and unavailable captures keep the previous aim and run");
                Check(f.RecaptureAim(Keys.F8,t=>AimSession.FromPoint(t,new Point(90,80),game.ClientSize)),
                    "A different start key replaces the point");
                var next=Field<AimSession>(f,"aim");
                Check(next!=first && next.Status.Contains("(90, 80)") && next.Updates==7 && !next.Delivered &&
                    !next.Waiting && engine==Field<Engine>(f,"engine") && engine.FourCount==1 && engine.FourHeld &&
                    engine.Count==count && engine.Progress(sequence,1050).Value.RemainingMs==70 &&
                    !game.ReceivedFocus && game.Bounds==home,
                    "A new point resets only delivery timing and retains the hold, sequence, count and window");
                Click(run);
            }
        }
        static void TrayRestore()
        {
            using(var game=new PrivateGame())
            using(var f=new MainForm()){
                Field<Timer>(f,"timer").Stop();
                game.Show();
                Application.DoEvents();
                var target=GameTarget(game);
                Bind(f,target);
                var home=game.Bounds;
                var front=GetForegroundWindow();
                Click(Field<Button>(f,"run"));
                Sample(f,1000,false);
                var engine=Field<Engine>(f,"engine");
                var recover=typeof(MainForm).GetMethod("RecoverFromTray",Private);
                var pause=typeof(MainForm).GetMethod("ToggleTrayPause",Private);
                Click(Field<Button>(f,"parkToggle"));
                Check(Outside(game) && engine.FourHeld,"Tray restoration setup parks the running game");
                pause.Invoke(f,new object[]{1100L});
                int count=engine.Count;
                recover.Invoke(f,null);
                recover.Invoke(f,null);
                Sample(f,1200,true);
                Sample(f,1300,false);
                Check(game.Bounds==home && !Outside(game) && !engine.FourHeld && engine.Count==count &&
                    front==GetForegroundWindow(),"Tray recovery while paused is idempotent and sends no input");
                int active=game.Activations;
                pause.Invoke(f,new object[]{1400L});
                Sample(f,1500,false);
                Sample(f,2000,false);
                Check(game.Activations==active+1 && engine.FourHeld && engine.FourCount==2 &&
                    game.Bounds==home && !game.ReceivedFocus,"Resuming re-arms a restored background target once");
                ShowWindow(game.Handle,7);
                Application.DoEvents();
                recover.Invoke(f,null);
                Sample(f,2100,false);
                Check(!IsIconic(game.Handle) && !Outside(game) && engine.Running && front==GetForegroundWindow(),
                    "Tray restoration detects a fresh native minimize even before the next sample");
                Click(Field<Button>(f,"run"));
            }
        }
        [STAThread] public static int Main()
        {
            try{
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                DirectPlayDisplay(GameDisplay.FullScreen);
                DirectPlayDisplay(GameDisplay.Maximized);
                RecaptureAim();
                TrayRestore();
                Run();
                WaitForAim();
                MinimizeWhileAiming();
                RealMinimize();
                WindowsMinimizeAfterReturn(false,true);
                WindowsMinimizeAfterReturn(true,true);
                WindowsMinimizeAfterReturn(false,false);
                WindowsMinimizeAfterReturn(true,false);
                MinimizeHelperWhileParked();
                RestoreAboveCover(true,false);
                RestoreAboveCover(true,true);
                RestoreAboveCover(false,false);
                RestoreAboveCover(false,true);
                NativeRestoreRearms(true);
                NativeRestoreRearms(false);
                InterruptedAim();
                return 0;
            }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        }
    }
}
