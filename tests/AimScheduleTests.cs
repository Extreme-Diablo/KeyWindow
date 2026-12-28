using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace KeyWindow
{
    internal static class AimScheduleTests
    {
        // These values are only compared by the scheduler, never passed to Win32.
        static readonly IntPtr Helper=new IntPtr(11), Other=new IntPtr(22);

        static void Check(bool ok,string message)
        {
            if(!ok)throw new InvalidOperationException(message);
        }

        static void Transitions()
        {
            var s=new AimSchedule();
            Check(!s.CanTransfer(0,true,false,IntPtr.Zero) && !s.PauseKeys(false),"Direct play");
            Check(!s.CanTransfer(10,false,false,Helper) && s.PauseKeys(false),"Missing switch guard");
            Check(!s.CanTransfer(169,false,false,Other) && s.PauseKeys(false),"Early resume");
            Check(!s.CanTransfer(170,false,false,Other) && !s.PauseKeys(false),"Candidate reset key deadline");
            Check(!s.CanTransfer(328,false,false,Other) && s.CanTransfer(329,false,false,Other),"Candidate stability");
            Check(s.PauseKeys(true),"Keys during physical move");
            s.Retry();
            Check(s.Pending && !s.PauseKeys(false),"Retry after interrupted move paused keys");
            Check(!s.CanTransfer(330,false,false,Other) && !s.CanTransfer(489,false,false,Other)
                && s.CanTransfer(490,false,false,Other),"Interrupted move reused stale deadline");
            s.Delivered();
            Check(!s.CanTransfer(800,false,false,Helper) && !s.CanTransfer(1200,false,false,Helper)
                && !s.Pending && !s.PauseKeys(false),"Duplicate delivery when switching apps");
            Console.WriteLine("PASS independent focus and cursor deadlines, interrupted transfer retry and no duplicate delivery");

            Check(!s.CanTransfer(1300,false,true,IntPtr.Zero) && s.Pending && !s.PauseKeys(false),"Cursor re-entry");
            Check(!s.CanTransfer(1500,false,false,Helper) && s.CanTransfer(1660,false,false,Helper),"Cursor recovery");
            s.Delivered();
            Check(!s.CanTransfer(1700,true,false,IntPtr.Zero) && !s.PauseKeys(false),"Return to game");
            Check(!s.CanTransfer(1800,false,false,Helper) && s.PauseKeys(false),"Missing new guard");
            Check(s.CanTransfer(1960,false,false,Helper) && !s.PauseKeys(false),"New transfer did not settle");
            Console.WriteLine("PASS cursor re-entry retries without a key pause, game re-entry resets the focus guard");
            s.Delivered();
            s.Reset();
            Check(s.Pending && !s.CanTransfer(2000,false,false,Helper) && s.Settling,
                "Native recovery reused the previous transfer or its deadline");
            Check(s.CanTransfer(2160,false,false,Helper) && !s.Settling,"Native recovery did not settle");
            Console.WriteLine("PASS native restore schedules a fresh transfer without a foreground change");
        }

        static void DeliveryFailures()
        {
            var retry=new DeliveryRetry();
            long now=1000;
            foreach(int delay in new[]{200,500,1000}){
                var log=retry.Failed("조준 좌표 2/4",delay==500 ? 0 : 1460,now,301);
                Check(log.Contains("301ms") && log.Contains(delay+"ms 후") &&
                    !retry.Ready(now+delay-1) && retry.Ready(now+delay),"Retry deadline or error log");
                now+=delay;
            }
            bool exhausted=false;
            try{retry.Failed("조준 좌표 1/4",1460,now,300);}
            catch(TransientInputException e){exhausted=e.Message.Contains("3회 소진");}
            Check(exhausted && retry.Count==3,"Fourth failure must request recovery");
            Console.WriteLine("PASS timeouts and unspecified failures retry at 200/500/1000 ms then request recovery");
            retry.Reset();
            Check(retry.Count==0 && retry.Ready(0),"Retry leaked across sessions");
            foreach(int error in new[]{5,1400}){
                bool refused=false;
                try{retry.Failed("활성 알림",error,now,0);}
                catch(InvalidOperationException e){refused=!(e is TransientInputException) && e.Message.Contains("Win32 "+error);}
                Check(refused && retry.Count==0,"Non-transient error scheduled an unsafe retry");
            }
            Console.WriteLine("PASS reset clears old deadlines and permanent errors fail immediately");
        }

        static long DeferPosition(AimPositionRetry retry,long now,Point cursor)
        {
            Check(!retry.Deferred && retry.Count==0 && retry.Ready(now,Helper,cursor),"Position retry was not reset");
            int attempt=0;
            foreach(int delay in new[]{200,500,1000}){
                attempt++;
                Check(retry.Failed(now,Helper,cursor)==delay && retry.Count==attempt && !retry.Deferred &&
                    !retry.Ready(now+delay-1,Helper,cursor) && retry.Ready(now+delay,Helper,cursor),
                    "Incorrect position retry deadline or count");
                now+=delay;
            }
            Check(retry.Failed(now,Helper,cursor)==0 && retry.Deferred,"Persistent clamp must defer positioning");
            return now;
        }

        static void FramePrediction()
        {
            var frames=new AimSession.FrameOffsets();
            var screen=new AimSession.FrameContext{Monitor=new IntPtr(31),Bounds=new Rectangle(0,0,2560,1440),
                Dpi=144,Style=0x00CF0000};
            Point lower,higher;
            if(!screen.Insets(120,out lower) || !screen.Insets(144,out higher))throw new Exception("Missing native frame metrics");
            string method;
            var predicted=frames.Predict(lower,120,screen,out method);
            Check(predicted==higher && method=="DPI 예측","Predict 125% to 150% before moving");
            var delta=new Size(3,5);
            var back=screen;
            back.Dpi=120;
            Check(frames.Predict(higher+delta,144,back,out method)==lower+delta,"Preserve custom padding on reverse transition");
            Check(frames.Predict(lower,120,back,out method)==lower && method=="현재 창","Same DPI must not rescale the window");
            Check(frames.Predict(lower,0,screen,out method)==lower,"Unavailable DPI keeps current padding");
            Console.WriteLine("PASS native 120 to 144 DPI offsets {0} -> {1}, reverse, fixed padding and fallback",lower,higher);

            // Recorded 1280x720 client at 125% (-1920,7) and 150% (0,0).
            // Use the measured destination regardless of the machine's theme.
            frames.Remember(screen,new Point(11,45));
            var origin=AimSession.DesiredOrigin(new Point(2090,1358),new Point(1009,565));
            var offset=frames.Predict(new Point(9,38),120,screen,out method);
            Check(origin-(Size)offset==new Point(1070,748) && method=="실측 재사용","Measured 150% frame lands on first request");
            var crossing=AimSession.DesiredOrigin(new Point(929,930),new Point(1009,565));
            Check(crossing-(Size)offset==new Point(-91,320),"Window spans the desktop origin");
            Console.WriteLine("PASS recorded mixed-DPI placement preserves the original anchor and signed screen coordinates");
            var changed=screen;
            for(int i=0;i<6;i++){
                changed=screen;
                switch(i){
                    case 0: changed.Monitor=new IntPtr(32);break;
                    case 1: changed.Dpi=168;break;
                    case 2: changed.Bounds.Offset(-1920,7);break;
                    case 3: changed.Style^=0x40000;break;
                    case 4: changed.Extended=0x200;break;
                    case 5: changed.Menu=true;break;
                }
                frames.Predict(lower,120,changed,out method);
                Check(method!="실측 재사용","Stale measurement after a display or style change "+i);
            }
            frames.Remember(screen,higher+delta);
            Check(frames.Predict(lower,120,screen,out method)==higher+delta,"Replace an old measurement");
            Check(new AimSession.FrameOffsets().Predict(lower,120,screen,out method)==higher && method=="DPI 예측",
                "A new run cannot inherit another game's measurement");
            Console.WriteLine("PASS measured padding is isolated by monitor, layout, scale, style, menu and run");
        }

        static void PositionFailures()
        {
            var aim=new Point(990,524);
            Check(AimSession.DesiredOrigin(new Point(-370,62),aim)==new Point(-1360,-462) &&
                AimSession.DesiredOrigin(new Point(1200,-120),aim)==new Point(210,-644) &&
                AimSession.DesiredOrigin(aim,aim)==Point.Empty,"Signed client origin across desktop axes");
            Console.WriteLine("PASS aim offsets preserve negative monitor coordinates and cross the desktop origin");

            var retry=new AimPositionRetry();
            var cursor=new Point(-100,-60);
            long now=1000;
            // Move one axis at a time, then change foreground with a stationary cursor.
            foreach(var next in new[]{new Point(-132,-60),new Point(-100,-28),cursor}){
                now=DeferPosition(retry,now,cursor);
                var front=next==cursor ? Other : Helper;
                Check(!retry.Ready(now+999,front,next),"New position bypassed the minimum cooldown");
                now+=1000;
                Check(!retry.Ready(now,Helper,new Point(-131,-29)) && retry.Deferred,
                    "Subthreshold cursor drift restarted positioning");
                Check(retry.Ready(now,front,next) && !retry.Deferred && retry.Count==0,
                    "A 32px axis change or a new window did not restore the retry budget");
            }
            now=DeferPosition(retry,now,cursor)+60000;
            Check(!retry.Ready(now,Helper,cursor) && retry.Deferred,"Time alone restarted a clamped move");
            retry.Reset();
            Check(retry.Ready(now,Helper,cursor) && !retry.Deferred && retry.Count==0 &&
                retry.Failed(now,Helper,cursor)==200,"Explicit reset did not clear deferral");
            retry.Reset();
            Check(retry.Ready(now,Helper,cursor) && retry.Count==0,"Reset retained a pending position deadline");
            Console.WriteLine("PASS bounded positioning retries, cooldown, cursor and focus recovery, explicit reset");
        }

        static void BackgroundInput()
        {
            using(var r=new ReceiverForm()){
                var held=(Label)typeof(ReceiverForm).GetField("held",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(r);
                var p=TestProfiles.WithRules();
                p.RandomEnabled=false;
                p.MinPress=p.MaxPress=20;
                var sequence=new KeySequence{Slot=1,Trigger=Keys.F5,Steps={
                    new SequenceStep{Key=Keys.A,WaitMs=100},new SequenceStep{Key=Keys.B,WaitMs=100}}};
                var target=Target.ForTest(r.Handle);
                var engine=new Engine(target,p);
                var s=new AimSchedule();
                engine.Start(0);
                engine.StartSequence(sequence,0);
                engine.Tick(0,false);
                // No eligible window while the button is held or cursor is over the game.
                // Afterwards switch recipients too quickly for a coordinate transfer.
                for(int t=10;t<=10000;t+=10){
                    var front=t<=6000 ? IntPtr.Zero : (t/100)%2==0 ? Helper : Other;
                    Check(!s.CanTransfer(t,false,t>3000 && t<=6000,front),"Unsafe transfer");
                    engine.Tick(t,false,s.PauseKeys(false));
                    Application.DoEvents();
                    if(t<170)Check(!engine.FourHeld && held.Text=="—","Switch guard did not release keys");
                    else Check(engine.FourHeld && engine.FourCount==2 && held.Text.Contains("4"),"Hold lost or repeated");
                }
                Check(s.Pending && engine.PressCount(Keys.D1)>=19 && engine.PressCount(Keys.A)>30
                    && engine.PressCount(Keys.B)>30,"Blocked cursor stalled regular or sequence keys");
                Console.WriteLine("PASS ten seconds of unavailable cursor, game hover and rapid app changes keep repeat, hold and sequence active");
                Check(s.CanTransfer(10160,false,false,Helper),"Stable helper was rejected");
                engine.Tick(10160,false,s.PauseKeys(true));
                Application.DoEvents();
                Check(held.Text=="—","Receiver still held a key during move");
                s.Delivered();
                engine.Tick(10300,false,s.PauseKeys(false));
                engine.Tick(10310,false,s.PauseKeys(false));
                Application.DoEvents();
                Check(engine.FourHeld && engine.FourCount==3 && held.Text.Contains("4"),"Hold not restored exactly once");
                s.Retry();
                int before=engine.Count;
                engine.Stop();
                engine.Tick(12000,false,s.PauseKeys(false));
                Application.DoEvents();
                Check(!engine.Running && engine.Count==before && held.Text=="—" && !target.Foreground,"Stop left keys or changed focus");
                Console.WriteLine("PASS transfer releases and restores hold once, stop while pending leaves hidden receiver idle");
            }
        }

        static void DirectPlay()
        {
            using(var r=new ReceiverForm()){
                var held=(Label)typeof(ReceiverForm).GetField("held",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(r);
                var p=TestProfiles.WithRules();
                p.RandomEnabled=false;
                p.MinPress=p.MaxPress=20;
                p.Rules.Find(rule=>rule.Key==Keys.D1).Pause=false;
                p.Rules.Find(rule=>rule.Key==Keys.D2).Delay=35;
                p.Rules.Find(rule=>rule.Key==Keys.D4).Pause=false;
                var seq=new KeySequence{Slot=1,Trigger=Keys.F5,Steps={
                    new SequenceStep{Key=Keys.A,WaitMs=100},new SequenceStep{Key=Keys.B,WaitMs=100}}};
                var target=Target.ForTest(r.Handle);
                bool focused=true;
                var engine=new Engine(target,p,null,()=>focused);
                engine.Start(0);
                engine.StartSequence(seq,0);
                engine.Tick(0,false);
                Application.DoEvents();
                Check(engine.ForegroundOnly && !engine.FocusPaused && engine.FourHeld &&
                    held.Text.Contains("1") && held.Text.Contains("A"),"Direct play did not start its inputs");

                // Lose focus while a repeat, an unchecked hold and a sequence key are down.
                focused=false;
                int before=engine.Count;
                for(int t=10;t<=990;t+=10)engine.Tick(t,false);
                Application.DoEvents();
                var next=engine.Progress(seq,990).Value;
                Check(engine.Running && engine.FocusPaused && engine.Count==before && !engine.FourHeld &&
                    held.Text=="—" && next.Paused && !next.Down && next.Index==1 && next.RemainingMs==100,
                    "Focus loss left a key down, emitted input or advanced the sequence wait");
                Console.WriteLine("PASS direct play suspends every row and releases sequence and held keys on focus loss");

                focused=true;
                engine.Tick(1000,false);
                engine.Tick(1034,false);
                Check(!engine.FocusPaused && engine.FourHeld && engine.FourCount==2 &&
                    engine.PressCount(Keys.D1)==2 && engine.PressCount(Keys.D2)==0,
                    "Resume duplicated a held key, replayed overdue repeats or skipped a delay");
                engine.Tick(1035,false);
                engine.Tick(1099,false);
                Check(engine.PressCount(Keys.D2)==1 && engine.PressCount(Keys.B)==0,"Resume deadline off by one");
                engine.Tick(1100,false);
                Check(engine.PressCount(Keys.B)==1 && engine.PressCount(Keys.A)==1,"Sequence restarted on focus return");
                engine.Tick(1120,false); // B up; 100 ms to the next A.
                focused=false;
                engine.Tick(1160,false);
                engine.Tick(1900,false);
                Check(engine.Progress(seq,1900).Value.RemainingMs==60,"An interrupted wait was discarded");
                focused=true;
                engine.Tick(2000,false);
                engine.Tick(2059,false);
                Check(engine.PressCount(Keys.A)==1,"Sequence resumed before the remaining wait elapsed");
                engine.Tick(2060,false);
                Check(engine.PressCount(Keys.A)==2 && engine.FourCount==3,"Sequence failed to loop after a second switch");
                Console.WriteLine("PASS direct play resumes each hold once, honors row delays and preserves the remaining sequence wait");

                focused=false;
                engine.Tick(2070,false);
                before=engine.Count;
                engine.Stop();
                focused=true;
                engine.Tick(3000,false);
                Application.DoEvents();
                Check(!engine.Running && !engine.FocusPaused && engine.Count==before && engine.SequenceCount==0 &&
                    held.Text=="—" && !target.Foreground,"Stopped direct play resumed or retained input");
                Console.WriteLine("PASS stopping during a focus pause prevents automatic resume");

                focused=false;
                engine.Start(4000);
                engine.Tick(5000,false);
                Check(engine.Running && engine.FocusPaused && engine.Count==0,"Unfocused start posted a key");
                focused=true;
                engine.Tick(5100,false);
                engine.Tick(5150,false);
                engine.Tick(5160,true);
                engine.Tick(5600,true);
                Check(!engine.FocusPaused && engine.FourHeld && engine.PressCount(Keys.D1)==2 &&
                    engine.PressCount(Keys.D2)==1,"Manual pause must apply only to checked rows");
                focused=false;
                engine.Tick(5610,true);
                Application.DoEvents();
                Check(engine.FocusPaused && !engine.FourHeld && held.Text=="—","Focus loss during manual pause missed unchecked rows");
                engine.Stop();
                Console.WriteLine("PASS unfocused start stays silent and manual pause retains selective behavior");
            }
        }

        [STAThread] public static int Main()
        {
            try{
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Transitions();
                DeliveryFailures();
                FramePrediction();
                PositionFailures();
                BackgroundInput();
                DirectPlay();
                return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}
