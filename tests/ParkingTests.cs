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
        static int hudOpens;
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
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

        // A real captioned window is needed to check positions. Never activate it or
        // let it receive clicks, even when it covers another window during a test.
        sealed class PrivateGame : Form
        {
            internal bool ReceivedFocus;
            internal int Presses;
            internal int Activations,FourDowns,FourUps,AcceptedFours,AcceptedRepeats;
            internal int AdjustMoves,MoveRequests;
            internal int AimPoints;
            internal bool ChangeSize;
            internal bool BlockNextMove;
            internal bool MaximizeDuringActivation;
            [StructLayout(LayoutKind.Sequential)]
            struct WindowPos
            {
                public IntPtr handle,after;
                public int x,y,width,height;
                public uint flags;
            }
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
                if(m.Msg==0x200 && m.LParam.ToInt64()==((30<<16)|60))AimPoints++;
                if(m.Msg==0x46){ // WM_WINDOWPOSCHANGING, private window only
                    var pos=(WindowPos)Marshal.PtrToStructure(m.LParam,typeof(WindowPos));
                    if((pos.flags&2)==0)MoveRequests++;
                    if((pos.flags&2)==0 && AdjustMoves>0){
                        AdjustMoves--;
                        pos.x+=17;
                        pos.y-=9;
                        if(BlockNextMove){pos.flags|=2u;BlockNextMove=false;}
                        if(ChangeSize){
                            pos.width=Width+32;
                            pos.height=Height+20;
                            pos.flags&=~1u;
                        }
                        Marshal.StructureToPtr(pos,m.LParam,false);
                    }
                }
                if(m.Msg==7)ReceivedFocus=true;
                // Model a game that loses skill input on minimize. A background
                // activation must arrive after restoration before keys count again.
                if(m.Msg==5 && m.WParam.ToInt64()==1)accepting=false; // WM_SIZE, SIZE_MINIMIZED
                if(m.Msg==6){
                    accepting=(m.WParam.ToInt64()&0xffff)==1 && !IsIconic(m.HWnd);
                    if(accepting)Activations++;
                    if(accepting && MaximizeDuringActivation){
                        MaximizeDuringActivation=false;
                        SetWindowLong(m.HWnd,-16,GetWindowLong(m.HWnd,-16)|0x01000000);
                    }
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
            f.OpenHud=delegate{
                hudOpens++;
                throw new InvalidOperationException("An inactive private window requested HUD capture");
            };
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
                var aim=AimSession.FromPoint(target,new Point(60,30),Field<Engine>(f,"engine").GameSize);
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
                // Exercise four-digit label widths independently of the real receiver geometry.
                var display=AimSession.FromPoint(target,new Point(1830,1030),new Size(1920,1080));
                typeof(AimSession).GetProperty("Updates").GetSetMethod(true).Invoke(display,new object[]{128});
                typeof(MainForm).GetField("aim",Private).SetValue(f,display);
                var meter=Field<Label>(f,"meter");
                foreach(bool edited in new[]{false,true}){
                    typeof(MainForm).GetField("dirty",Private).SetValue(f,edited);
                    typeof(MainForm).GetMethod("UpdateView",Private).Invoke(f,null);
                    Check(meter.Text.Contains("화면 밖 이동") && meter.Text.Contains("시작 좌표 (1830, 1030)") &&
                        meter.Text.Contains("좌표 전달 128회") && TextRenderer.MeasureText(meter.Text,meter.Font).Width<=meter.Width,
                        "The parked status fits the full aim count with unsaved changes = "+edited);
                }
                typeof(MainForm).GetField("aim",Private).SetValue(f,aim);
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
                Check(Field<string>(f,"lastRecovery").Contains("최소화 해제"),"A native restore records the correct synchronization source");
                var pause=typeof(MainForm).GetMethod("ToggleTrayPause",Private);
                pause.Invoke(f,new object[]{2900L});
                pause.Invoke(f,new object[]{3100L});
                schedule.Delivered();
                Sample(f,3300,false);
                Sample(f,3600,false);
                Check(Field<string>(f,"lastRecovery").Contains("트레이 일시정지 해제"),
                    "Resuming from the tray does not report an unrelated native restore");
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
                        "Automatic background transition first uses "+method+" · running="+engine.Running+
                        " · switching="+(GetForegroundWindow()==IntPtr.Zero)+" · button="+toggle.Text+
                        " · status="+Field<Label>(f,"meter").Text);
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
        static object AimCall(AimSession aim,string name,params object[] args)
        {
            return typeof(AimSession).GetMethod(name,Private).Invoke(aim,args);
        }
        static void PredictedAim()
        {
            var oldDpi=SetThreadDpiAwarenessContext(new IntPtr(-4));
            try{
                using(var game=new PrivateGame()){
                    game.Show();
                    Application.DoEvents();
                    var home=game.Bounds;
                    var size=game.ClientSize;
                    var anchor=new Point(75,60);
                    var cursor=game.PointToScreen(anchor)+new Size(84,72);
                    var target=GameTarget(game);
                    var aim=AimSession.FromPoint(target,anchor,size);
                    var engine=new Engine(target,TestProfiles.WithRules(),null);
                    var trace=new System.Collections.Generic.List<string>();
                    aim.Log=(action,detail)=>trace.Add("["+action+"] "+detail);
                    var type=typeof(AimSession);
                    var sourceDpi=type.GetField("initialDpi",Private);
                    var sourceMonitor=type.GetField("initialMonitor",Private);
                    var inset=type.GetField("offset",Private);
                    var front=GetForegroundWindow();
                    try{
                        for(int pass=0;pass<3;pass++){
                            Check((bool)AimCall(aim,"BeginMove",cursor),"Capture the private window before prediction "+pass);
                            // Only simulate the departure frame. Use the real destination
                            // DPI, window manager, client measurement and restoration.
                            uint to=(uint)sourceDpi.GetValue(aim),from=to==144 ? 120u : 144u;
                            var style=new AimSession.FrameContext{Style=GetWindowLong(game.Handle,-16),
                                Extended=GetWindowLong(game.Handle,-20)};
                            Point first,last;
                            if(!style.Insets(from,out first) || !style.Insets(to,out last))throw new Exception("Frame metrics unavailable");
                            var custom=pass==0 ? Size.Empty : new Size(3,4);
                            var actual=(Point)inset.GetValue(aim);
                            inset.SetValue(aim,actual+(Size)first-(Size)last+custom);
                            sourceDpi.SetValue(aim,from);
                            sourceMonitor.SetValue(aim,new IntPtr(-1));
                            trace.Clear();
                            game.MoveRequests=0;
                            bool aligned=(bool)AimCall(aim,"PositionAt",cursor);
                            string method=pass==2 ? "실측 재사용" : "DPI 예측";
                            Check(trace.Exists(line=>line.Contains("[조준 이동]") && line.Contains(method)) &&
                                game.MoveRequests==1 && aligned==(pass!=1),"Only the custom unlearned frame misses on the first move "+pass);
                            if(!aligned)Check((bool)AimCall(aim,"CorrectFrame") && game.MoveRequests==2 &&
                                trace.Exists(line=>line.Contains("[조준 보정]")),"Correct a measured mismatch exactly once");
                            Check(game.PointToScreen(anchor)==cursor && game.ClientSize==size && !game.ReceivedFocus,
                                "Predicted or corrected placement preserves the anchor without resizing or focus");
                            if(pass==0)aim.Restore(); // Interrupted moves must not teach a measurement.
                            else{
                                type.GetField("sent",Private).SetValue(aim,4);
                                AimCall(aim,"CompleteMove",engine);
                            }
                            Check(game.Bounds==home && GetForegroundWindow()==front && !game.ReceivedFocus,
                                "Prediction restores the private window without changing foreground");
                        }
                    }finally{aim.Restore();}
                }
            }finally{SetThreadDpiAwarenessContext(oldDpi);}
        }
        static void ShiftedAim()
        {
            var oldDpi=SetThreadDpiAwarenessContext(new IntPtr(-4));
            try{
                using(var game=new PrivateGame()){
                    game.Show();
                    Application.DoEvents();
                    var target=GameTarget(game);
                    var home=game.Bounds;
                    var point=new Point(75,60);
                    var size=game.ClientSize;
                    var cursor=game.PointToScreen(point)+new Size(80,70);
                    var log=new System.Collections.Generic.List<string>();
                    var engine=new Engine(target,TestProfiles.WithRules(),(text,ok)=>log.Add(text));
                    engine.Start(0);
                    var aim=AimSession.FromPoint(target,point,size);
                    try{
                        aim.Log=(action,detail)=>{if(action=="조준 환경")game.Left+=28;};
                        Check(!(bool)AimCall(aim,"BeginMove",cursor) && game.Left==home.Left+28 &&
                            !aim.Waiting && engine.Running,"A move during logging invalidates the snapshot without stopping input");
                        home=game.Bounds;
                        aim.Log=(action,detail)=>log.Add("["+action+"] "+detail);
                        var dpi=typeof(AimSession).GetField("initialDpi",Private);
                        uint windowDpi=(uint)dpi.GetValue(aim);
                        foreach(bool resize in new[]{false,true}){
                            Check((bool)AimCall(aim,"BeginMove",cursor),"The latest user position becomes the restore point");
                            game.AdjustMoves=1;
                            game.ChangeSize=resize;
                            if(resize)dpi.SetValue(aim,windowDpi==96u ? 144u : 96u);
                            Check(!(bool)AimCall(aim,"PositionAt",cursor) && aim.Waiting &&
                                !aim.Delivered && aim.Updates==0 && !game.ReceivedFocus,
                                "A shifted private window never counts a transfer, size drift = "+resize);
                            Check((bool)AimCall(aim,"CorrectFrame") && game.PointToScreen(point)==cursor &&
                                game.ClientSize==size,"Measured frame correction restores the exact client point and size");
                            aim.Restore();
                            Check(game.Bounds==home && !aim.Waiting && !aim.Delivered && !game.ReceivedFocus,
                                "Restoration after correction preserves the original bounds without activating the target");
                        }
                        Check(log.Exists(s=>s.Contains("[조준 환경]") && s.Contains("커서 화면") &&
                                s.Contains(((windowDpi*100+48)/96)+"% ("+windowDpi+" DPI)") && s.Contains("창 DPI "+windowDpi)) &&
                            log.Exists(s=>s.Contains("[조준 이동]") && s.Contains("위치·크기 불일치") &&
                                s.Contains("요청 창") && s.Contains("실제 영역")) &&
                            log.Exists(s=>s.Contains("[조준 보정]") && s.Contains(" · 일치 · ")) &&
                            log.Exists(s=>s.Contains("[조준 복원]") && s.Contains("복원 창") && s.Contains("실제 영역")),
                            "Position diagnostics show monitor, DPI, movement mismatch, correction and restoration");
                        AimCall(aim,"BeginMove",cursor);
                        dpi.SetValue(aim,windowDpi==96u ? 144u : 96u);
                        game.AdjustMoves=1;
                        game.ChangeSize=true;
                        Check(!(bool)AimCall(aim,"PositionAt",cursor),"Private DPI transition initially changes client size");
                        // Complete the pending DPI adjustment before the helper's correction.
                        game.ClientSize=size;
                        game.Location=game.Location+(Size)(cursor-(Size)game.PointToScreen(point));
                        game.MoveRequests=0;
                        Check((bool)AimCall(aim,"CorrectFrame") && game.MoveRequests==0 &&
                            game.PointToScreen(point)==cursor && game.ClientSize==size,
                            "A settled client needs no corrective move or size-change stop");
                        aim.Restore();
                        game.ChangeSize=false;
                        for(int i=1;i<=4;i++){
                            AimCall(aim,"BeginMove",cursor);
                            game.AdjustMoves=2;
                            Check(!(bool)AimCall(aim,"PositionAt",cursor) && !(bool)AimCall(aim,"CorrectFrame"),
                                "Persistent position clamp does not pass alignment");
                            typeof(AimSession).GetField("sent",Private).SetValue(aim,2);
                            AimCall(aim,"PositionFailed",i*2000L,GetForegroundWindow(),cursor,engine);
                            engine.Tick(i*2000L,false,aim.Waiting);
                            Check(game.Bounds==home && !aim.Delivered && !aim.Waiting && aim.Updates==0 &&
                                (int)typeof(AimSession).GetField("sent",Private).GetValue(aim)==0 && engine.Running &&
                                engine.FourHeld && aim.PositionStatus==(i==4 ? "조준 보류" : "조준 재시도"),
                                "A rejected move restores the target, clears partial transfers and keeps keys running");
                        }
                        aim.ResetAfterMinimize();
                        Check(aim.PositionStatus=="" && !aim.Delivered,"Position deferral clears on a fresh delivery cycle");
                        AimCall(aim,"BeginMove",cursor);
                        AimCall(aim,"PositionAt",cursor);
                        game.Left+=13;
                        Check(!(bool)AimCall(aim,"StillAligned",9000L,GetForegroundWindow(),cursor,engine) &&
                            game.Bounds==home && engine.Running && !aim.Delivered && aim.Updates==0,
                            "A late position shift discards partial delivery and keeps input running");

                        AimCall(aim,"BeginMove",cursor);
                        AimCall(aim,"PositionAt",cursor);
                        game.AdjustMoves=2;
                        bool failed=false;
                        try{aim.Restore();}
                        catch(InvalidOperationException e){
                            failed=e.Message.Contains("복구 실패") && e.Message.Contains("실제 영역");
                        }
                        Check(failed && !aim.Delivered && aim.Waiting,"Unverified restoration remains an error with measured bounds");
                        aim.Restore();
                        AimCall(aim,"BeginMove",cursor);
                        AimCall(aim,"PositionAt",cursor);
                        typeof(AimSession).GetField("sent",Private).SetValue(aim,4);
                        aim.Log=(action,detail)=>{if(action=="조준 복원")game.Width+=15;};
                        failed=false;
                        try{AimCall(aim,"CompleteMove",engine);}
                        catch(TargetInvocationException e){failed=e.InnerException.Message.Contains("게임 영역 크기 변경");}
                        Check(failed && !aim.Delivered && aim.Updates==0 && !game.ReceivedFocus,
                            "A resize during restoration cannot count or enable automatic parking");
                    }finally{aim.Restore();engine.Stop();}
                }
            }finally{SetThreadDpiAwarenessContext(oldDpi);}
        }
        static void WindowedHudTransitions()
        {
            using(var game=new PrivateGame()){
                game.Show();
                Application.DoEvents();
                var target=GameTarget(game);
                var background=GetForegroundWindow();
                Check(background!=IntPtr.Zero && background!=target.Window,"The private game starts inactive");
                // Only the injected foreground snapshot changes. The real window never gains focus.
                var front=target.Window;
                var engine=new Engine(target,TestProfiles.WithRules(),readForeground:()=>front);
                TestHud source=null;
                int opens=0;
                engine.OpenHud=delegate{
                    opens++;
                    return source=new TestHud{Block="waiting"};
                };
                try{
                    engine.Start(0);
                    Check(opens==1 && engine.Count==0 && engine.HudBlock=="waiting",
                        "Windowed foreground start waits for a positive reading");
                    source.Block="town";
                    engine.Tick(100,false);
                    Check(engine.HudBlock=="town" && engine.Count==0,"Foreground town keeps ordinary input blocked");
                    front=background;
                    engine.Tick(200,false);
                    Check(source.Closed && opens==1 && engine.HudStatus==null && engine.FourHeld,
                        "Background input immediately ignores the old town reading and closes capture");
                    int count=engine.Count;
                    front=target.Window;
                    engine.Tick(300,false);
                    Check(opens==2 && !engine.FourHeld && engine.Count==count && engine.HudBlock=="waiting",
                        "Returning to the foreground requires a new positive reading");
                    source.Block=null;
                    engine.Tick(400,false);
                    Check(engine.FourHeld,"The fresh field reading re-arms the hold");
                    front=background;
                    engine.Tick(500,false,false,true);
                    count=engine.Count;
                    engine.Tick(600,false,false,true);
                    Check(source.Closed && !engine.FourHeld && engine.Count==count && opens==2,
                        "Tray suspension overrides background input");
                    engine.Tick(700,false);
                    Check(engine.FourHeld && opens==2,"Tray resume in the background skips capture");
                    engine.Stop();

                    var seq=new KeySequence{Slot=1,Trigger=Keys.F5,Steps={new SequenceStep{Key=Keys.B,WaitMs=300}}};
                    engine.StartSequence(seq,800);
                    Check(engine.SequenceOnly && engine.PressCount(Keys.B)==1 && opens==2 && !game.ReceivedFocus,
                        "A standalone background sequence sends its first key without opening capture");
                }finally{engine.Stop();}
            }
        }
        static void MissingForeground()
        {
            using(var game=new PrivateGame())
            using(var form=new MainForm()){
                Field<Timer>(form,"timer").Stop();
                game.Show();
                Application.DoEvents();
                var target=GameTarget(game);
                Bind(form,target);
                var front=GetForegroundWindow();
                var engine=new Engine(target,TestProfiles.WithRules(),readForeground:()=>front);
                typeof(MainForm).GetField("engine",Private).SetValue(form,engine);
                engine.Start(0);
                Application.DoEvents();
                int active=game.Activations;
                Check(active>0 && game.AcceptedFours==1,"Initial private background activation and hold");
                front=IntPtr.Zero;
                Sample(form,10,false);
                Sample(form,510,false);
                Field<CheckBox>(form,"autoPark").Checked=true;
                Sample(form,3000,false);
                Check(engine.ForegroundPending && !engine.FourHeld && game.FourUps==1 && !Outside(game) &&
                    Field<Label>(form,"meter").Text.Contains("활성 창 확인 대기") &&
                    (string)typeof(MainForm).GetMethod("TrayState",Private).Invoke(form,null)=="활성 창 확인 대기",
                    "Waiting releases keys once, reports the reason and blocks automatic parking");
                Field<CheckBox>(form,"autoPark").Checked=false;
                front=GetForegroundWindow();
                Sample(form,3100,false);
                Sample(form,3200,false);
                Check(!engine.ForegroundPending && game.Activations==active+1 && game.AcceptedFours==2 &&
                    engine.FourHeld && !game.ReceivedFocus,"Returning to another app re-arms background input exactly once");
                Click(Field<Button>(form,"run"));
            }
        }
        static void AutomaticRecovery()
        {
            var context=SetThreadDpiAwarenessContext(new IntPtr(-4));
            try{
                using(var game=new PrivateGame())
                using(var form=new MainForm()){
                    Field<Timer>(form,"timer").Stop();
                    game.Show();
                    Application.DoEvents();
                    var target=GameTarget(game);
                    Bind(form,target);
                    var home=game.Bounds;
                    var run=Field<Button>(form,"run");
                    Click(run);
                    var engine=Field<Engine>(form,"engine");
                    var seq=new KeySequence{Slot=1,Trigger=Keys.F5,Steps={
                        new SequenceStep{Key=Keys.A,WaitMs=700},new SequenceStep{Key=Keys.B,WaitMs=100}}};
                    engine.StartSequence(seq,10);
                    Sample(form,10,false);
                    Sample(form,200,false);
                    var aim=AimSession.FromPoint(target,new Point(60,30),game.ClientSize);
                    typeof(MainForm).GetField("aim",Private).SetValue(form,aim);
                    var cursor=game.PointToScreen(new Point(150,120));
                    AimCall(aim,"BeginMove",cursor);
                    AimCall(aim,"PositionAt",cursor);
                    typeof(AimSession).GetField("sent",Private).SetValue(aim,2);
                    int count=engine.Count;
                    int activations=game.Activations;
                    string title=game.Text;
                    var waits=new System.Collections.Generic.List<string>();
                    engine.LogRecoveryWait=waits.Add;
                    var trace=new System.Collections.Generic.List<string>();
                    aim.Log=(action,detail)=>trace.Add(action+" · "+detail);
                    game.Text="temporarily unavailable";
                    Sample(form,300,false);
                    Sample(form,2300,false);
                    var progress=engine.Progress(seq,2300).Value;
                    Check(engine.Running && engine.RecoveryPending && engine.Count==count && !engine.FourHeld &&
                        progress.Paused && progress.RemainingMs==600 && game.Bounds!=home &&
                        Field<Label>(form,"meter").Text.Contains("자동 복구 대기"),
                        "A title change mid-aim suspends the same run, preserving its sequence and restore point");
                    Sample(form,4300,false);
                    Check(waits.Count==1 && waits[0].Contains("창 제목 불일치"),
                        "Repeated recovery checks do not log the same waiting reason again");
                    game.Text=title;
                    var pause=typeof(MainForm).GetMethod("ToggleTrayPause",Private);
                    pause.Invoke(form,new object[]{4400L});
                    Sample(form,6000,false);
                    Check(engine.RecoveryPending && game.Activations==activations && engine.Count==count,
                        "Tray pause prevents automatic recovery after the game responds");
                    pause.Invoke(form,new object[]{6200L});
                    Sample(form,6300,false);
                    Check(!engine.WaitingForWindow && game.Bounds==home && !aim.Delivered && aim.Updates==0 &&
                        !aim.Waiting && game.Activations==activations+1 && !game.ReceivedFocus && engine.Count==count &&
                        Field<string>(form,"lastRecovery").Contains("자동 복구 완료"),
                        "Automatic recovery verifies restoration and reactivates once before issuing new input");
                    Check(trace.Exists(entry=>entry.Contains("전달 중단 · 자동 복구") && entry.Contains("전달 2/4")) &&
                        Field<string>(form,"lastRecovery").Contains("6000ms 경과 · 확인 3회"),
                        "An interrupted transfer records progress and successful recovery reports elapsed time and checks");
                    engine.Tick(6400,false);
                    Application.DoEvents();
                    Check(engine==Field<Engine>(form,"engine") && engine.FourHeld && game.AcceptedFours==2 &&
                        engine.Progress(seq,6400).Value.RemainingMs==600 && engine.PressCount(Keys.A)==1,
                        "Recovery resumes the hold and remaining wait without replaying a completed step");

                    game.Hide();
                    Sample(form,6500,false);
                    Check(engine.RecoveryPending && !engine.FourHeld,"A hidden game pauses without sending fresh input");
                    Click(run);
                    game.Show();
                    Sample(form,9800,false);
                    Check(!engine.Running && !engine.WaitingForWindow && !game.ReceivedFocus && !Field<Engine>(form,"engine").Running,
                        "A manual stop cancels recovery even after the same game returns");
                }
            }finally{SetThreadDpiAwarenessContext(context);}
        }
        static void ClientSizeTolerance()
        {
            var context=SetThreadDpiAwarenessContext(new IntPtr(-4));
            try{
                foreach(bool clipped in new[]{false,true})
                using(var game=new PrivateGame())
                using(var form=new MainForm()){
                    Field<Timer>(form,"timer").Stop();
                    game.Show();
                    Application.DoEvents();
                    var target=GameTarget(game);
                    Bind(form,target);
                    Field<CheckBox>(form,"autoPark").Checked=false;
                    Click(Field<Button>(form,"run"));
                    var engine=Field<Engine>(form,"engine");
                    var schedule=Field<StopSchedule>(form,"schedule");
                    schedule.After(1000,1);
                    var start=game.ClientSize;
                    var changes=new System.Collections.Generic.List<string>();
                    engine.Area.Log=(action,detail)=>changes.Add(action+" · "+detail);
                    var point=clipped ? new Point(start.Width-1,start.Height-1) : new Point(60,30);
                    Check(form.RecaptureAim(Keys.F1,t=>AimSession.FromPoint(t,point,start)),
                        "Capture the private receiver before a small client resize");
                    var aim=engine.ReadAim();
                    if(clipped){
                        game.ClientSize=start-new Size(0,1);
                        bool blocked=false;
                        try{AimSession.ButtonPoint(target,aim);}
                        catch(InvalidOperationException){blocked=true;}
                        Check(blocked && changes.Count==0,"A one-pixel shrink cannot click a clipped anchor");
                    }else{
                        // Both extremes must be accepted relative to the original size.
                        foreach(var delta in new[]{new Size(0,1),new Size(-5,5),new Size(5,-5)}){
                            var actual=start+delta;
                            game.ClientSize=actual;
                            var home=game.Bounds;
                            engine.CheckGameSize();
                            Check(engine.GameSize==start && engine.FourHeld && schedule.Armed &&
                                AimSession.ButtonPoint(target,aim)==point,
                                "Small client changes keep the original baseline and click point "+delta);
                            var cursor=game.PointToScreen(point)+new Size(80,70);
                            try{
                                Check((bool)AimCall(aim,"BeginMove",cursor) && (bool)AimCall(aim,"PositionAt",cursor) &&
                                    game.ClientSize==actual && game.PointToScreen(point)==cursor,
                                    "Aim uses the measured client without resizing it "+delta);
                            }finally{aim.Restore();}
                            Check(game.Bounds==home && game.ClientSize==actual && !game.ReceivedFocus,
                                "Restoring the aim preserves the measured bounds "+delta);
                        }
                        Check(changes.Count==3 && changes[0].Contains("게임 영역 크기 허용") &&
                            changes[0].Contains("시작 "+start.Width+"×"+start.Height) &&
                            changes[0].Contains("현재 "+start.Width+"×"+(start.Height+1)) &&
                            changes[0].Contains("허용 범위 ±5픽셀"),
                            "An accepted change is logged once across polling, clicks and aim restoration");
                        var beforeMove=game.Bounds;
                        var measured=start+new Size(1,0);
                        try{
                            var cursor=game.PointToScreen(point)+new Size(80,70);
                            AimCall(aim,"BeginMove",cursor);
                            AimCall(aim,"PositionAt",cursor);
                            game.ClientSize=measured;
                            Check((bool)AimCall(aim,"StillAligned",1300L,GetForegroundWindow(),cursor,engine),
                                "Small client changes during delivery retain the exact aim");
                            aim.PrepareRecovery();
                            Check(game.Location==beforeMove.Location && game.ClientSize==measured &&
                                !aim.Moving && !aim.Delivered && engine.GameSize==start && changes.Count==4,
                                "Recovery restores the position with the new dimensions and the original baseline");
                        }finally{aim.Restore();}
                        game.ClientSize=start+new Size(5,-5);
                        engine.CheckGameSize();
                        Check(form.RecaptureAim(Keys.F1,t=>AimSession.FromPoint(t,new Point(70,40),game.ClientSize)),
                            "Recapture after a five-pixel change stays in the same run");
                        game.ClientSize=start+new Size(6,-5);
                    }
                    Sample(form,1020,false);
                    Check(!engine.Running && !engine.FourHeld && game.FourUps==game.FourDowns &&
                        !schedule.Armed && !game.ReceivedFocus && (Field<string>(form,"lastStop") ?? "").Contains("크기"),
                        clipped ? "A clipped anchor stops input even inside the tolerance band" :
                            "A sixth pixel stops input even after recapture at five pixels");
                }
            }finally{SetThreadDpiAwarenessContext(context);}
        }
        enum ResizeCase { Button, DeliveredAim, SequenceOnly, Parked, ExternalRestore, Maximize }
        static void ResizeDuringRun()
        {
            var context=SetThreadDpiAwarenessContext(new IntPtr(-4));
            try{
                foreach(ResizeCase scenario in Enum.GetValues(typeof(ResizeCase)))
                using(var game=new PrivateGame())
                using(var form=new MainForm()){
                    Field<Timer>(form,"timer").Stop();
                    game.Show();
                    Application.DoEvents();
                    var target=GameTarget(game);
                    Bind(form,target);
                    Field<CheckBox>(form,"autoPark").Checked=false;
                    bool sequence=scenario==ResizeCase.SequenceOnly;
                    if(sequence){
                        // Enter the same start path without activating the game to press F5.
                        var profile=Field<Profile>(form,"profile");
                        profile.MinPress=profile.MaxPress=100;
                        var seq=new KeySequence{Slot=1,Trigger=Keys.F5,Steps={
                            new SequenceStep{Key=Keys.D4,WaitMs=100}}};
                        var single=(Engine)typeof(MainForm).GetMethod("CreateEngine",Private)
                            .Invoke(form,new object[]{GameDisplay.Windowed});
                        typeof(MainForm).GetField("engine",Private).SetValue(form,single);
                        single.StartSequence(seq,1000);
                        typeof(MainForm).GetMethod("RunStarted",Private).Invoke(form,new object[]{1000L});
                    }else Click(Field<Button>(form,"run"));
                    var engine=Field<Engine>(form,"engine");
                    var schedule=Field<StopSchedule>(form,"schedule");
                    schedule.After(1000,1);
                    var size=game.ClientSize;
                    if(scenario==ResizeCase.DeliveredAim){
                        var aim=AimSession.FromPoint(target,new Point(80,60),size);
                        var transfer=(AimSchedule)typeof(AimSession).GetField("schedule",Private).GetValue(aim);
                        transfer.CanTransfer(0,false,false,IntPtr.Zero);
                        transfer.Delivered();
                        typeof(MainForm).GetField("aim",Private).SetValue(form,aim);
                    }
                    var home=game.Bounds;
                    home.Offset(18,12);
                    game.Location=home.Location;
                    Sample(form,1010,false);
                    var saved=Field<AimSession>(form,"aim");
                    Check(game.Bounds==home && game.ClientSize==size && engine.Running && schedule.Armed &&
                        engine.SequenceOnly==sequence && game.FourDowns==game.FourUps+1 &&
                        (scenario==ResizeCase.DeliveredAim ? saved!=null && saved.Delivered : saved==null),
                        "A position-only change preserves input and the schedule in "+scenario);

                    if(scenario==ResizeCase.Parked || scenario==ResizeCase.ExternalRestore){
                        Click(Field<Button>(form,"parkToggle"));
                        Check(Outside(game) && game.ClientSize==size,"Off-screen resize setup for "+scenario);
                    }
                    int presses=game.Presses;
                    var bounds=scenario==ResizeCase.ExternalRestore ? home : game.Bounds;
                    var style=GetWindowLong(game.Handle,-16);
                    try{
                        // Resize only this private receiver. External restoration moves it back in the same call.
                        if(!SetWindowPos(game.Handle,IntPtr.Zero,bounds.Left,bounds.Top,bounds.Width+40,bounds.Height+24,0x214) ||
                            game.ClientSize==size)throw new Exception("Failed to resize private receiver in "+scenario);
                        if(scenario==ResizeCase.Maximize)SetWindowLong(game.Handle,-16,style|0x01000000);
                        Sample(form,1020,false);
                        Check(!engine.Running && !engine.WaitingForWindow && !engine.FourHeld && engine.SequenceCount==0 &&
                            game.FourUps==game.FourDowns && game.Presses==presses && !schedule.Armed &&
                            !Outside(game) && Field<AimSession>(form,"aim")==null && Field<Target>(form,"target")==target &&
                            (Field<string>(form,"lastStop") ?? "").Contains("크기"),
                            "A client resize stops input, releases D4, cancels the schedule and leaves the game visible in "+scenario);
                    }finally{
                        if(scenario==ResizeCase.Maximize)SetWindowLong(game.Handle,-16,style);
                    }
                    game.Bounds=home;
                    Sample(form,5000,false);
                    Sample(form,62000,false);
                    Sample(form,63000,false);
                    var current=Field<Engine>(form,"engine");
                    Check((current==null || !current.Running) && game.Presses==presses && !game.ReceivedFocus,
                        "Restoring the original size never restarts input or sends the cancelled return in "+scenario);
                }
            }finally{SetThreadDpiAwarenessContext(context);}
        }
        static void SetDisplayStyle(PrivateGame game,Target target,int style,Size client)
        {
            SetWindowLong(game.Handle,-16,style);
            if(!SetWindowPos(game.Handle,IntPtr.Zero,0,0,0,0,0x237))
                throw new Exception("Could not refresh the private window style");
            // Removing WS_CAPTION may expand the client. Keep its physical
            // dimensions fixed so we exercise a pure display-mode transition.
            var area=new AimSession.GameArea(Size.Empty);
            area.Verify(target);
            var current=area.Current;
            if(current!=client){
                var outer=game.Size+client-current;
                if(!SetWindowPos(game.Handle,IntPtr.Zero,0,0,outer.Width,outer.Height,0x216))
                    throw new Exception("Could not update the private test frame");
            }
            new AimSession.GameArea(client).Verify(target);
        }
        static void DisplayChanges()
        {
            var previous=SetThreadDpiAwarenessContext(new IntPtr(-4));
            try{DisplayChangesInPixels();}
            finally{SetThreadDpiAwarenessContext(previous);}
        }
        static void DisplayChangesInPixels()
        {
            using(var game=new PrivateGame())
            using(var form=new MainForm()){
                Field<Timer>(form,"timer").Stop();
                game.Show();
                Application.DoEvents();
                var target=GameTarget(game);
                Bind(form,target);
                var run=Field<Button>(form,"run");
                Click(run);
                var engine=Field<Engine>(form,"engine");
                var held=engine.FourCount;
                var style=GetWindowLong(game.Handle,-16);
                // Change only the style bits. No desktop or real monitor setting changes.
                foreach(int flag in new[]{0x01000000,0x00C00000}){
                    try{
                        bool maximized=flag==0x01000000;
                        SetDisplayStyle(game,target,maximized ? style|flag : style&~flag,engine.GameSize);
                        Sample(form,held*1000,false);
                        int presses=game.Presses;
                        Sample(form,held*1000+100,false);
                        Check(engine.Running && engine.ForegroundOnly && engine.FocusPaused && !engine.FourHeld &&
                            game.Presses==presses && Field<GameDisplay>(form,"runDisplay")==
                            (maximized ? GameDisplay.Maximized : GameDisplay.FullScreen),
                            "An unchanged client entering direct play pauses all background input, maximized = "+maximized);
                    }finally{SetDisplayStyle(game,target,style,engine.GameSize);}
                    Sample(form,held*1000+200,false);
                    Sample(form,held*1000+300,false);
                    held++;
                    Check(engine.Running && !engine.ForegroundOnly && engine.FourHeld && engine.FourCount==held &&
                        !game.ReceivedFocus,"Windowed mode resumes the existing run once without taking focus");
                }
                var home=game.Bounds;
                game.AdjustMoves=1;
                game.BlockNextMove=true;
                Field<CheckBox>(form,"autoPark").Checked=true;
                Sample(form,4100,false);
                Sample(form,4200,false);
                Check(!Outside(game) && game.Bounds==home && engine.Running && engine.FourHeld &&
                    Field<string>(form,"parkingError")!=null,"A constrained parking move restores the client and defers only parking");
                Field<CheckBox>(form,"autoPark").Checked=false;
                int previousPresses=game.Presses;
                game.MaximizeDuringActivation=true;
                engine.WindowRestored();
                try{
                    Sample(form,5000,false);
                    Sample(form,5100,false);
                    Check(engine.ForegroundOnly && engine.FocusPaused && !engine.FourHeld && game.Presses==previousPresses,
                        "A mode change inside WM_ACTIVATE blocks background input before the next sample");
                }finally{SetDisplayStyle(game,target,style,engine.GameSize);}
                Sample(form,5200,false);
                Click(Field<Button>(form,"parkToggle"));
                Check(Outside(game),"Off-screen mode change starts parked");
                try{
                    SetDisplayStyle(game,target,style&~0x00C00000,engine.GameSize);
                    Sample(form,5300,false);
                    Check(!Outside(game) && engine.Running && engine.ForegroundOnly && engine.FocusPaused &&
                        !engine.FourHeld,"An off-screen game switching to borderless mode is restored and paused");
                }finally{SetDisplayStyle(game,target,style,engine.GameSize);}
                Click(run);
            }
        }
        static void PointRetries()
        {
            var oldDpi=SetThreadDpiAwarenessContext(new IntPtr(-4));
            try{
                using(var game=new PrivateGame()){
                    game.Show();
                    Application.DoEvents();
                    var target=GameTarget(game);
                    var anchor=new Point(60,30);
                    var home=game.Bounds;
                    var front=GetForegroundWindow();
                    var trace=new System.Collections.Generic.List<string>();
                    var engine=new Engine(target,TestProfiles.WithRules(),(detail,ok)=>trace.Add(detail));
                    var aim=AimSession.FromPoint(target,anchor,game.ClientSize);
                    aim.Log=(action,detail)=>trace.Add("["+action+"] "+detail);
                    var sent=typeof(AimSession).GetField("sent",Private);
                    var retry=(DeliveryRetry)typeof(AimSession).GetField("pointRetry",Private).GetValue(aim);
                    int attempts=0;
                    Action<int> begin=confirmed=>{
                        var cursor=game.PointToScreen(anchor)+new Size(60+(++attempts)*4,60);
                        Check((bool)AimCall(aim,"BeginMove",cursor) && (int)sent.GetValue(aim)==confirmed &&
                            (bool)AimCall(aim,"PositionAt",cursor) && game.PointToScreen(anchor)==cursor,
                            "Fresh geometry resumes at point "+(confirmed+1)+"/4");
                    };
                    Action send=()=>AimCall(aim,"SendPoint",100L,System.Diagnostics.Stopwatch.StartNew(),engine,front);
                    Action<int> fail=error=>{
                        AimCall(aim,"PointFailed",1000L,305L,error,engine,front);
                        // Settling ticks call RestorePixels even though the window is already home.
                        AimCall(aim,"RestorePixels","활성 창 전환 대기");
                        Check(!aim.Moving && !aim.Delivered && !aim.Waiting && game.Bounds==home && !retry.Ready(1100),
                            "Backoff keeps acknowledged points separate from the restored window");
                    };
                    try{
                        begin(0);
                        send();send();
                        fail(1460);
                        begin(2);
                        fail(0);
                        begin(2);
                        send();
                        fail(1460);
                        begin(3);
                        Check(game.AimPoints==3 && !aim.Delivered && aim.Updates==0 && retry.Count==3,
                            "Repeated failures at 3/4 then 4/4 never replay an acknowledged point");
                        bool exhausted=false;
                        try{fail(1460);}
                        catch(TargetInvocationException e){exhausted=e.InnerException is TransientInputException;}
                        Check(exhausted && game.Bounds==home && !aim.Delivered,"Exhaustion also restores before recovery");
                        aim.PrepareRecovery();
                        begin(3);
                        send();
                        Check((int)sent.GetValue(aim)==4 && game.AimPoints==4 && !aim.Delivered &&
                            trace.Exists(s=>s.Contains("[조준 이동] 3/4")) && trace.Exists(s=>s.Contains("[조준 이동] 4/4")),
                            "Point retry logs show the resumed step and exactly four acknowledgements");
                        AimCall(aim,"CompleteMove",engine);
                        Check(aim.Delivered && aim.Updates==1 && game.Bounds==home && !game.ReceivedFocus,
                            "Only final restoration counts a retried transfer");
                        aim.ResetAfterMinimize();
                        begin(0);send();fail(1460);
                        aim.ResetAfterMinimize();
                        begin(0);
                        Check(retry.Count==0,"A minimize or mode reset cancels the pending point retry");
                        send();fail(1460);
                        typeof(AimSession).GetField("resumeFront",Private).SetValue(aim,game.Handle);
                        begin(0);
                        Check(GetForegroundWindow()==front && !game.ReceivedFocus,"Changed foreground discards partial progress");
                    }finally{aim.Restore();}
                }
            }finally{SetThreadDpiAwarenessContext(oldDpi);}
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
                AimCall(aim,"PointFailed",1000L,303L,1460,engine,GetForegroundWindow());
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
                PredictedAim();
                ShiftedAim();
                WindowedHudTransitions();
                MissingForeground();
                AutomaticRecovery();
                ClientSizeTolerance();
                ResizeDuringRun();
                DisplayChanges();
                PointRetries();
                InterruptedAim();
                Check(hudOpens==0,"No HUD capture for ordinary, off-screen, minimized or restored background windows");
                return 0;
            }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        }
    }
}
