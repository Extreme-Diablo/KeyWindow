using System;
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
                var log=retry.Failed("조준 좌표 2/4",delay==500 ? 0 : 1460,now,151);
                Check(log.Contains("151ms") && log.Contains(delay+"ms 후") &&
                    !retry.Ready(now+delay-1) && retry.Ready(now+delay),"Retry deadline or error log");
                now+=delay;
            }
            bool exhausted=false;
            try{retry.Failed("조준 좌표 1/4",1460,now,150);}
            catch(InvalidOperationException e){exhausted=e.Message.Contains("3회 소진");}
            Check(exhausted && retry.Count==3,"Fourth failure must stop retries");
            Console.WriteLine("PASS timeouts and unspecified failures retry at 200/500/1000 ms then stop");
            retry.Reset();
            Check(retry.Count==0 && retry.Ready(0),"Retry leaked across sessions");
            foreach(int error in new[]{5,1400}){
                bool refused=false;
                try{retry.Failed("활성 알림",error,now,0);}
                catch(InvalidOperationException e){refused=e.Message.Contains("Win32 "+error);}
                Check(refused && retry.Count==0,"Non-transient error scheduled an unsafe retry");
            }
            Console.WriteLine("PASS reset clears old deadlines and permanent errors fail immediately");
        }

        static void BackgroundInput()
        {
            using(var r=new ReceiverForm()){
                var held=(Label)typeof(ReceiverForm).GetField("held",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(r);
                var p=Profile.Default();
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

        [STAThread] public static int Main()
        {
            try{
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Transitions();
                DeliveryFailures();
                BackgroundInput();
                return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}
