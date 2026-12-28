using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace KeyWindow
{
    internal static class CrossProcess
    {
        const string Caption="KeyWindow local receiver test";
        const int SlowReplyMs=190, LateReplyMs=450;
        const string LateReplyDone="late point handled";
        static volatile bool senderStopped;
        sealed class Hidden : NativeWindow, IDisposable
        {
            public bool Activated;
            public bool DelayPoints;
            public int KeysAtLastPoint;
            public readonly List<int> Points=new List<int>();
            public List<string> Log=new List<string>();
            public Hidden()
            {
                CreateHandle(new CreateParams { Caption=Caption, Style=unchecked((int)0x80000000), ExStyle=0x08000080 });
            }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg==7 || (m.Msg==6 && (m.WParam.ToInt64()&65535)!=0)) Activated=true;
                if (m.Msg==0x200) // WM_MOUSEMOVE
                {
                    Points.Add(m.LParam.ToInt32());
                    if (DelayPoints && Points.Count==1) Thread.Sleep(SlowReplyMs);
                    if (DelayPoints && Points.Count==2)
                    {
                        Thread.Sleep(LateReplyMs);
                        Console.WriteLine(LateReplyDone);
                        Console.Out.Flush();
                    }
                    KeysAtLastPoint=Log.Count;
                    m.Result=IntPtr.Zero;
                    return;
                }
                if (m.Msg==0x100 || m.Msg==0x101)
                {
                    Log.Add(((Keys)m.WParam.ToInt32()).ToString()+(m.Msg==0x100 ? "+" : "-"));
                    m.Result=IntPtr.Zero;
                    return;
                }
                base.WndProc(ref m);
            }
            public void Dispose() { DestroyHandle(); }
        }
        static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
        static int Receiver()
        {
            using (var one=new Hidden{DelayPoints=true})
            using (var two=new Hidden())
            {
                // Keep pumping the receiver until Stop has posted all final releases.
                ThreadPool.QueueUserWorkItem(delegate { senderStopped=Console.ReadLine()=="stopped"; });
                Console.WriteLine(one.Handle.ToInt64());
                Console.Out.Flush();
                Stopwatch watch=Stopwatch.StartNew();
                while (watch.ElapsedMilliseconds<10000 && !senderStopped)
                {
                    Application.DoEvents();
                    Thread.Sleep(4);
                }
                Require(senderStopped,"Sender did not signal completion");
                Application.DoEvents();
                Require(!one.Activated && !two.Activated && two.Log.Count==0,"Control or focus failure");
                Require(one.Points.Count==3 && one.Points[0]==((70<<16)|120) &&
                    one.Points[1]==((89<<16)|153) && one.Points[2]==((170<<16)|201) && two.Points.Count==0 &&
                    one.KeysAtLastPoint==0,"Point retry changed the keyboard log or reached the wrong window");
                foreach (string k in new[] {"D1","D2","D3","D4","E"})
                {
                    var events=one.Log.FindAll(s=>s==k+"+" || s==k+"-");
                    Require(events.Count%2==0,"Missing release for "+k);
                    for (int i=0;i<events.Count;i++)
                        Require(events[i]==k+(i%2==0 ? "+" : "-"),"Unpaired input for "+k);
                    int n=events.Count/2;
                    Require(k=="D4" ? n==1 : n>=3,"Incorrect count for "+k+": "+n);
                }
                Require(one.Log.IndexOf("D4+") < one.Log.LastIndexOf("D1+") &&
                        one.Log.IndexOf("D4-") > one.Log.LastIndexOf("E+"),"D4 did not span the repeating keys");
                Console.WriteLine("PASS one continuous D4 press across the other keys' repeats");
                Console.WriteLine("PASS cross-process receiver and same-title control, no activation. Events "+one.Log.Count);
                return 0;
            }
        }
        [STAThread] public static int Main(string[] args)
        {
            try
            {
                if (args.Length==1 && args[0]=="receiver") return Receiver();
                var info=new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,"receiver"){
                    UseShellExecute=false, CreateNoWindow=true, WindowStyle=ProcessWindowStyle.Hidden,
                    RedirectStandardInput=true, RedirectStandardOutput=true, RedirectStandardError=true
                };
                using (var child=Process.Start(info))
                {
                    IntPtr h=new IntPtr(long.Parse(child.StandardOutput.ReadLine()));
                    bool refused=false;
                    try { Target.ForTest(h); } catch(InvalidOperationException) {refused=true;}
                    Require(refused,"Foreign window accepted by local demo");
                    // Only the two hidden windows belonging to this test child are used.
                    var ctor=typeof(Target).GetConstructor(BindingFlags.Instance|BindingFlags.NonPublic,
                        null,new[]{typeof(IntPtr),typeof(uint),typeof(bool),typeof(string)},null);
                    Target t=(Target)ctor.Invoke(new object[]{h,(uint)child.Id,false,Caption});
                    var e=new Engine(t,TestProfiles.WithRules());
                    int error;
                    // This reply exceeds the previous 150 ms limit but fits the 300 ms budget.
                    Require(AimSession.TrySendPoint(h,new Point(120,70),out error),
                        "Expected success for a "+SlowReplyMs+" ms WM_MOUSEMOVE response, error="+error);
                    Require(!t.Foreground && e.Count==0,"Slow response activated the receiver or generated keys");
                    Console.WriteLine("PASS cross-process WM_MOUSEMOVE accepts a "+SlowReplyMs+" ms response");
                    var elapsed=Stopwatch.StartNew();
                    bool sent=AimSession.TrySendPoint(h,new Point(153,89),out error);
                    elapsed.Stop();
                    Require(!sent && (error==0 || error==1460) && elapsed.ElapsedMilliseconds>=240 && elapsed.ElapsedMilliseconds<1000,
                        "Expected a bounded WM_MOUSEMOVE timeout, got sent="+sent+", error="+error+", ms="+elapsed.ElapsedMilliseconds);
                    Require(!t.Foreground && e.Count==0,"Timeout activated the receiver or generated keys");
                    // A timeout leaves the receiving thread busy. Wait for its signal, not a guessed delay.
                    var ready=child.StandardOutput.ReadLineAsync();
                    Require(ready.Wait(3000) && ready.Result==LateReplyDone,"Timed-out point handler did not finish");
                    Require(AimSession.TrySendPoint(h,new Point(201,170),out error),"WM_MOUSEMOVE retry failed: "+error);
                    Require(!t.Foreground && e.Count==0,"Retry activated the receiver or generated keys");
                    Console.WriteLine("PASS "+LateReplyMs+" ms WM_MOUSEMOVE response times out after "+
                        elapsed.ElapsedMilliseconds+" ms and the next point succeeds");
                    var watch=Stopwatch.StartNew();
                    e.Start(0);
                    while (watch.ElapsedMilliseconds<1400)
                    {
                        Thread.Sleep(15);
                        e.Tick(watch.ElapsedMilliseconds,false);
                        Require(!t.Foreground,"Receiver acquired foreground");
                    }
                    e.Stop();
                    child.StandardInput.WriteLine("stopped");
                    child.StandardInput.Close();
                    Require(child.WaitForExit(11000),"Receiver timeout");
                    Console.Write(child.StandardOutput.ReadToEnd());
                    Require(child.ExitCode==0,child.StandardError.ReadToEnd());
                    Require(!t.Valid,"Target still valid after exit");
                    Console.WriteLine("PASS foreign demo PID rejected, cross-process target invalidated on exit");
                }
                return 0;
            }
            catch(Exception ex) { Console.Error.WriteLine("FAIL "+ex); return 1; }
        }
    }
}
