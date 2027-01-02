using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace KeyWindow
{
    // Deterministic timestamps and a private invisible Win32 target. No physical input.
    internal static class SequenceTests
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }

        sealed class Receiver : NativeWindow, IDisposable
        {
            readonly List<string> events = new List<string>();
            readonly HashSet<Keys> down = new HashSet<Keys>();
            bool unexpected;
            internal Receiver()
            {
                CreateHandle(new CreateParams { Style=unchecked((int)0x80000000), ExStyle=0x08000080, Width=320, Height=200 });
            }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg==7 || (m.Msg==6 && (m.WParam.ToInt64()&65535)!=0)) unexpected=true;
                if (m.Msg==0x204 || m.Msg==0x205)
                {
                    bool press=m.Msg==0x204;
                    if (!(press ? down.Add(Keys.RButton) : down.Remove(Keys.RButton))) unexpected=true;
                    events.Add(press ? "RMB+" : "RMB-");
                    m.Result=IntPtr.Zero;
                    return;
                }
                if (m.Msg==0x100 || m.Msg==0x101)
                {
                    Keys key=(Keys)m.WParam.ToInt32();
                    bool press=m.Msg==0x100;
                    long scan=m.LParam.ToInt64() & 0x01ff0000;
                    if (key==Keys.RControlKey && scan!=0x011d0000) unexpected=true;
                    if (key==Keys.RMenu && scan!=0x01380000) unexpected=true;
                    if (!(press ? down.Add(key) : down.Remove(key))) unexpected=true;
                    events.Add(key.ToString()+(press ? "+" : "-"));
                    m.Result=IntPtr.Zero;
                    return;
                }
                base.WndProc(ref m);
            }
            internal void Expect(string expected)
            {
                Application.DoEvents();
                string actual=string.Join(" ",events);
                Check(!unexpected && actual==expected,"Unexpected activation or key pairs. Expected ["+expected+"], got ["+actual+"]");
                events.Clear();
            }
            internal void AllUp()
            {
                Check(down.Count==0,"A key was not released.");
            }
            internal Engine Bind(Profile profile)
            {
                return new Engine(Target.ForTest(Handle),profile);
            }
            public void Dispose() { if (Handle!=IntPtr.Zero) DestroyHandle(); }
        }

        static Profile Settings()
        {
            Profile p=TestProfiles.WithRules();
            p.MinPress=p.MaxPress=20;
            p.RandomEnabled=false;
            p.Rules.Clear();
            p.Rules.Add(new KeyRule { Key=Keys.D4, Hold=true, Pause=true });
            p.Rules.Add(new KeyRule { Key=Keys.E, Interval=100, RandomMs=1000, PressMs=20, Pause=true });
            return p;
        }
        static KeySequence Pair(Keys trigger, Keys first, int wait, Keys second, int lastWait)
        {
            KeySequence s=new KeySequence { Trigger=trigger };
            s.Steps.Add(new SequenceStep { Key=first, WaitMs=wait });
            s.Steps.Add(new SequenceStep { Key=second, WaitMs=lastWait });
            return s;
        }
        sealed class BoundaryRandom : Random
        {
            internal int Draws;
            public override int Next(int minValue,int maxValue)
            {
                if(minValue==0 && maxValue==1)return 0; // Fixed zero-duration press.
                return Draws++%2==0 ? minValue : maxValue-1;
            }
        }
        static void RepeatTiming(bool enabled,int interval,int spread,int shortest,int longest)
        {
            using(var r=new Receiver()){
                var p=Settings();
                p.Rules.Clear();
                p.RandomEnabled=enabled;
                p.MinPress=p.MaxPress=0;
                p.Rules.Add(new KeyRule{Key=Keys.E,Interval=interval,RandomMs=spread,Delay=25});
                var random=new BoundaryRandom();
                var e=new Engine(Target.ForTest(r.Handle),p,timerRandom:random);
                e.Start(0);
                e.Tick(24,false);
                r.Expect("");
                long now=25;
                foreach(int gap in new[]{shortest,longest}){
                    e.Tick(now,false);
                    e.Tick(now,false); // Release before checking the next deadline.
                    r.Expect("E+ E-");
                    now+=gap;
                    e.Tick(now-1,false);
                    r.Expect("");
                }
                e.Tick(now,false);
                e.Stop();
                r.Expect("E+ E-");
                r.AllUp();
                Check(random.Draws==(enabled && spread>0 ? 3 : 0),"Unexpected interval draws");
            }
            Console.WriteLine("PASS repeat "+interval+" +/- "+spread+" enabled="+enabled+
                " schedules "+shortest+".."+longest+" ms after the initial delay");
        }
        static void Standalone()
        {
            using (var r=new Receiver())
            {
                var e=r.Bind(Settings());
                var seq=Pair(Keys.F5,Keys.A,100,Keys.B,150);
                e.StartSequence(seq,0);
                r.Expect("A+");
                Check(e.SequenceOnly && e.Running && e.SequenceCount==1,"Standalone start");
                e.Tick(19,false);
                r.Expect("");
                e.Tick(20,false);
                r.Expect("A-");
                e.Tick(119,false);
                r.Expect("");
                e.Tick(120,false);
                r.Expect("B+");
                e.Tick(140,false);
                r.Expect("B-");
                e.Tick(289,false);
                Check(e.Running && e.SequenceCount==1,"Last wait ended early");
                r.Expect("");
                e.Tick(290,false);
                r.Expect("A+");
                Check(e.IsSequenceRunning(seq) && e.Count==3,"No next cycle after final wait");
                e.StartSequence(seq,295);
                r.Expect("A-");
                Check(!e.Running && !e.SequenceOnly && !e.IsSequenceRunning(seq) && e.SequenceCount==0,"Toggle stop");
                r.AllUp();
                e.StartSequence(seq,300);
                e.Stop();
                e.Stop();
                e.Tick(1200,false);
                r.Expect("A+ A-");
                r.AllUp();
                Check(!e.Running && e.SequenceCount==0 && e.Count==1,"Stop and fresh counters");
            }
            Console.WriteLine("PASS toggle loop, key-up waits, final wait, immediate toggle stop and restart");
        }
        static void RestartAndDisabled()
        {
            using (var r=new Receiver())
            {
                var e=r.Bind(Settings());
                var disabled=new KeySequence { Trigger=Keys.F8, Type=2 };
                e.StartSequence(disabled,0);
                Check(!e.Running && !e.IsSequenceRunning(disabled),"Disabled sequence started");
                var legacy=Pair(Keys.F7,Keys.C,10,Keys.D,10);
                legacy.Type=1;
                e.StartSequence(legacy,0);
                Check(!e.Running && !e.IsSequenceRunning(legacy),"Legacy mode started");
                var repeat=Pair(Keys.F6,Keys.A,10,Keys.B,10);
                e.StartSequence(repeat,0);
                e.StartSequence(disabled,10);
                r.Expect("A+");
                Check(e.IsSequenceRunning(repeat) && e.SequenceCount==1,"Disabled row interrupted a running loop");
                for (int t=10;t<=90;t+=10) e.Tick(t,false);
                r.Expect("A- B+ B- A+ A- B+");
                e.StartSequence(repeat,95);
                r.Expect("B-");
                e.Tick(400,false);
                Check(!e.Running && !e.IsSequenceRunning(repeat),"Toggle left an active loop");
                e.StartSequence(repeat,500);
                e.Tick(520,false);
                e.StartSequence(repeat,525);
                e.Tick(700,false);
                r.Expect("A+ A-");
                Check(!e.Running && !e.IsSequenceRunning(repeat),"Toggle during a wait did not stop");
                r.AllUp();
            }
            Console.WriteLine("PASS loop restart at first key, toggle off during wait, disabled and legacy modes ignored");
        }
        static void Parallel()
        {
            using (var r=new Receiver())
            {
                var e=r.Bind(Settings());
                e.Start(0);
                var seq=Pair(Keys.F6,Keys.A,100,Keys.B,0);
                e.StartSequence(seq,10);
                e.Tick(10,false);
                r.Expect("D4+ E+ A+");
                e.Tick(20,false);
                e.Tick(30,false);
                r.Expect("E- A-");
                e.Tick(100,false);
                e.Tick(120,false);
                r.Expect("E+ E-");
                e.Tick(130,false);
                e.Tick(150,false);
                r.Expect("B+ B- A+");
                e.StartSequence(seq,155);
                r.Expect("A-");
                Check(e.Running && !e.SequenceOnly && e.SequenceCount==0 && e.FourHeld && e.FourCount==1 &&
                      e.PressCount(Keys.E)==2 && e.PressCount(Keys.A)==2 && e.Count==6,"Independent schedules");
                e.Stop();
                r.Expect("D4-");
                r.AllUp();
            }
            Console.WriteLine("PASS independent repeat and hold, disabled random interval, no automatic stop");
        }
        static void SharedRules()
        {
            using (var r=new Receiver())
            {
                var e=r.Bind(Settings());
                e.Start(0);
                r.Expect("D4+ E+");
                var seq=Pair(Keys.F7,Keys.E,100,Keys.D4,30);
                e.StartSequence(seq,5);
                e.Tick(5,false);
                r.Expect("D4- E- E+");
                e.Tick(25,false);
                e.Tick(124,false);
                r.Expect("E-");
                e.Tick(125,false);
                e.Tick(145,false);
                e.Tick(174,false);
                r.Expect("D4+ D4-");
                Check(!e.FourHeld,"Sequence D4 incorrectly identified as a hold");
                e.StopSequence(seq);
                e.Tick(175,false);
                r.Expect("D4+ E+");
                Check(e.FourHeld && e.FourCount==3 && e.SequenceCount==0,"Shared bindings were not restored");
                e.Stop();
                r.Expect("D4- E-");
                r.AllUp();
            }
            Console.WriteLine("PASS shared output keys reserved until stopped and restored once");
        }
        static void Concurrent()
        {
            using (var r=new Receiver())
            {
                var e=r.Bind(Settings());
                var one=Pair(Keys.F3,Keys.A,0,Keys.A,0);
                var two=Pair(Keys.F4,Keys.A,0,Keys.B,0);
                var three=Pair(Keys.F3,Keys.C,20,Keys.D,0);
                one.Slot=1;
                two.Slot=2;
                three.Slot=3;
                e.StartSequence(one,0);
                e.StartSequence(two,0);
                e.StartSequence(three,0);
                e.Tick(0,false);
                r.Expect("A+ C+");
                Check(e.SequenceCount==3,"Parallel starts");
                e.Tick(20,false);
                r.Expect("C- A- A+");
                e.Tick(40,false);
                r.Expect("A- A+ B+ D+");
                e.Tick(60,false);
                r.Expect("D- B- A- A+ C+");
                e.StartSequence(one,61);
                e.StopSequence(new KeySequence { Slot=3, Trigger=Keys.F3 });
                r.Expect("A- C-");
                Check(e.Running && e.SequenceOnly && e.SequenceCount==1 && e.IsSequenceRunning(two),"Other loop was stopped");
                e.Tick(62,false);
                e.StartSequence(two,63);
                r.Expect("A+ A-");
                r.AllUp();
                Check(!e.Running && e.PressCount(Keys.A)==5,"Parallel runs did not finish");
            }
            Console.WriteLine("PASS concurrent rows, shared trigger and output keys, zero waits");
        }
        static void PauseRegularOnly()
        {
            using (var r=new Receiver())
            {
                var p=Settings();
                p.Rules[1].Pause=false;
                var e=r.Bind(p);
                var seq=Pair(Keys.F5,Keys.A,100,Keys.B,50);
                e.Start(0);
                e.StartSequence(seq,5);
                e.Tick(5,true);
                r.Expect("D4+ E+ A+ D4-");
                e.Tick(20,true);
                e.Tick(24,true);
                r.Expect("E-");
                e.Tick(25,true);
                e.Tick(100,true);
                e.Tick(120,true);
                e.Tick(124,true);
                r.Expect("A- E+ E-");
                e.Tick(125,true);
                e.Tick(145,true);
                e.Tick(194,true);
                r.Expect("B+ B-");
                e.Tick(195,true);
                e.StartSequence(seq,196);
                e.Tick(196,true);
                r.Expect("A+ A-");
                Check(!e.FourHeld && e.Running && e.SequenceCount==0,"A toggle resumed a paused regular row");
                e.Tick(197,false);
                e.Stop();
                r.Expect("D4+ D4-");
                r.AllUp();
            }
            Console.WriteLine("PASS pause keys affect checked rows only, preserving sequence presses, waits and toggles");
        }
        static void Suspend()
        {
            using (var r=new Receiver())
            {
                var e=r.Bind(Settings());
                var seq=Pair(Keys.F5,Keys.A,100,Keys.B,50);
                e.StartSequence(seq,0);
                e.Tick(5,true,suspendAll:true);
                e.Tick(900,false,suspendAll:true);
                r.Expect("A+ A-");
                r.AllUp();
                e.Tick(1000,false);
                e.Tick(1040,false,true);
                e.Tick(3040,false);
                e.Tick(3099,false);
                r.Expect("");
                e.Tick(3100,false);
                e.Tick(3105,false,true);
                r.Expect("B+ B-");
                r.AllUp();
                e.Tick(4100,false);
                e.Tick(4149,false);
                Check(e.Running,"Remaining final wait was lost");
                r.Expect("");
                e.Tick(4150,false);
                r.Expect("A+");
                e.StopSequence(seq);
                r.Expect("A-");
                e.Start(5000,true);
                e.StartSequence(seq,5010);
                e.Tick(5010,false,true);
                r.Expect("");
                e.Tick(5050,false);
                e.Stop();
                e.Tick(7000,false);
                r.Expect("A+ D4+ E+ A- D4- E-");
                r.AllUp();
            }
            Console.WriteLine("PASS full pause and aim wait release keys, preserve remaining time and defer starts");
        }
        static void MissingForeground()
        {
            using(var r=new Receiver()){
                var p=Settings();
                p.Rules.RemoveAll(rule=>rule.Key!=Keys.D4);
                p.Rules.Add(new KeyRule{Key=Keys.RButton,Hold=true,Pause=false});
                var reports=new List<string>();
                IntPtr front=r.Handle;
                var e=new Engine(Target.ForTest(r.Handle),p,
                    (text,recovered)=>reports.Add((recovered ? "+" : "-")+text),readForeground:()=>front);
                e.Start(0);
                front=IntPtr.Zero;
                e.Tick(10,false);
                front=r.Handle;
                e.Tick(100,false);
                r.Expect("D4+ RMB+");
                Check(!e.ForegroundPending && reports.Count==0,"Brief switch released holds or generated a warning");

                var seq=Pair(Keys.F5,Keys.A,100,Keys.B,100);
                e.StartSequence(seq,100);
                e.Tick(100,false);
                e.Tick(120,false);
                r.Expect("A+ A-");
                front=IntPtr.Zero;
                e.Tick(150,false);
                e.Tick(649,false);
                r.Expect("");
                Check(!e.ForegroundPending && e.FourHeld && reports.Count==0,"Early foreground timeout");
                e.Tick(650,false);
                r.Expect("D4- RMB-");
                r.AllUp();
                e.Tick(1000,false);
                e.Tick(2100,false);
                r.Expect("");
                var progress=e.Progress(seq,2100).Value;
                Check(e.Running && e.ForegroundPending && progress.Paused && progress.RemainingMs==70 &&
                    reports.Count==1 && reports[0].StartsWith("-") && reports[0].Contains("500ms"),
                    "Foreground wait stopped input permanently, changed the sequence or repeated its warning");
                front=r.Handle;
                e.Tick(2200,false);
                e.Tick(2269,false);
                r.Expect("D4+ RMB+");
                Check(!e.ForegroundPending && reports.Count==2 && reports[1].StartsWith("+") && reports[1].Contains("2050ms"),
                    "Missing or repeated foreground recovery report");
                e.Tick(2270,false);
                r.Expect("B+");
                front=IntPtr.Zero;
                e.Tick(2275,false);
                e.Tick(2775,false);
                r.Expect("B- D4- RMB-");
                r.AllUp();
                Check(e.ForegroundPending && reports.Count==3,"A new foreground gap did not start a fresh wait");
                r.Dispose();
                bool rejected=false;
                try { e.Tick(2800,false); }
                catch(InvalidOperationException){rejected=true;}
                Check(rejected && !e.Running && !e.ForegroundPending && reports.Count==3,
                    "A destroyed target was retained or falsely reported as recovered");
            }
            Console.WriteLine("PASS missing foreground releases holds once, preserves sequence wait, resumes and detects target loss");
        }
        static void ExtendedKeys()
        {
            using (var r=new Receiver())
            {
                var e=r.Bind(Settings());
                var extras=Pair(Keys.F6,Keys.RControlKey,0,Keys.RMenu,0);
                extras.Steps.Add(new SequenceStep { Key=Keys.Oem8, WaitMs=30 });
                e.StartSequence(extras,0);
                for (int t=20;t<=60;t+=20) e.Tick(t,false);
                r.Expect("RControlKey+ RControlKey- RMenu+ RMenu- Oem8+ Oem8-");
                e.StopSequence(extras);
                r.AllUp();
                Check(!e.Running,"Sequence with layout-dependent keys failed to complete");

                Profile modifiers=Settings();
                modifiers.Rules.Clear();
                modifiers.Rules.Add(new KeyRule { Key=Keys.ControlKey, Hold=true });
                var generic=r.Bind(modifiers);
                generic.Start(0);
                generic.StartSequence(extras,5);
                generic.Tick(5,false);
                r.Expect("ControlKey+ ControlKey- RControlKey+");
                generic.Stop();
                r.Expect("RControlKey-");
                r.AllUp();
            }
            Console.WriteLine("PASS right Ctrl/Alt extended scans, shared modifiers and scanless key");
        }
        static void LateAndClosed()
        {
            using (var r=new Receiver())
            {
                var e=r.Bind(Settings());
                e.StartSequence(Pair(Keys.F5,Keys.A,100,Keys.B,80),0);
                e.Tick(3000,false);
                e.Tick(3099,false);
                r.Expect("A+ A-");
                e.Tick(3100,false);
                r.Expect("B+");
                r.Dispose();
                bool failed=false;
                try { e.Tick(3101,false); }
                catch (InvalidOperationException) { failed=true; }
                Check(failed && !e.Running && e.SequenceCount==0,"Closed target left an active run");
            }
            Console.WriteLine("PASS late tick never skips the wait, invalidation clears all sequence state");
        }
        [STAThread] public static int Main()
        {
            try
            {
                using (var control=new Receiver())
                {
                    RepeatTiming(true,500,50,450,550);
                    RepeatTiming(true,100,1000,1,1100);
                    RepeatTiming(true,86400000,86400000,1,172800000);
                    RepeatTiming(true,500,0,500,500);
                    RepeatTiming(false,500,50,500,500);
                    Standalone();
                    RestartAndDisabled();
                    Parallel();
                    SharedRules();
                    Concurrent();
                    PauseRegularOnly();
                    Suspend();
                    MissingForeground();
                    ExtendedKeys();
                    LateAndClosed();
                    control.Expect("");
                }
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine("FAIL "+error);
                return 1;
            }
        }
    }
}
