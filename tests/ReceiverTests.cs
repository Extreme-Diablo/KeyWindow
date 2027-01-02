using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Linq;
using System.IO;

namespace KeyWindow
{
    internal class ReceiverTests
    {
        const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] static extern IntPtr GetThreadDpiAwarenessContext();
        [DllImport("user32.dll")] static extern bool AreDpiAwarenessContextsEqual(IntPtr a,IntPtr b);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
        static T Get<T>(object obj,string name){return (T)obj.GetType().GetField(name,Hidden).GetValue(obj);}
        static void Expect(bool ok,string text)
        {
            if(!ok)throw new Exception(text);
            Console.WriteLine("PASS "+text);
        }
        static void Sample(MainForm m,long now,params Keys[] keys)
        {
            m.SampleControls(true,k=>keys.Contains(k),now);
            Application.DoEvents();
        }
        static void Draw(ReceiverForm r)
        {
            typeof(Control).GetMethod("CreateControl",Hidden,null,new Type[]{typeof(bool)},null).Invoke(r,new object[]{true});
            r.PerformLayout();
            using(var bitmap=new Bitmap(r.Width,r.Height)){
                r.DrawToBitmap(bitmap,new Rectangle(0,0,bitmap.Width,bitmap.Height));
                bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"receiver.png"));
            }
        }
        sealed class PrivateGame : Form
        {
            internal int Messages;
            internal readonly List<Message> Buttons=new List<Message>();
            internal PrivateGame()
            {
                Text="디아블로 IV";
                ShowInTaskbar=false;
            }
            protected override void WndProc(ref Message m)
            {
                if(m.Msg>=0x201 && m.Msg<=0x20c){
                    Messages++;
                    Buttons.Add(m);
                    m.Result=new IntPtr(1);
                    return;
                }
                if(m.Msg==0x100 || m.Msg==0x101 || m.Msg==6 || m.Msg==7){
                    Messages++;
                    m.Result=IntPtr.Zero;
                    return;
                }
                base.WndProc(ref m);
            }
            internal Target Bind()
            {
                var owner=Target.ForTest(Handle);
                var ctor=typeof(Target).GetConstructor(Hidden,null,
                    new[]{typeof(IntPtr),typeof(uint),typeof(bool),typeof(string)},null);
                var game=(Target)ctor.Invoke(new object[]{Handle,owner.Pid,false,Text});
                typeof(Target).GetProperty("IsGame").GetSetMethod(true).Invoke(game,new object[]{true});
                return game;
            }
        }
        static void CheckButtonMessages()
        {
            using(var window=new PrivateGame()){
                window.ClientSize=new Size(600,320);
                var target=Target.ForTest(window.Handle);
                var buttons=new[]{Keys.LButton,Keys.RButton,Keys.MButton,Keys.XButton1,Keys.XButton2};
                foreach(var key in buttons)target.Post(key,true);
                foreach(var key in buttons.Reverse())target.Post(key,false);
                Application.DoEvents();
                var packets=window.Buttons;
                Expect(!target.Foreground && window.Messages==10 && packets.Select(m=>m.Msg).SequenceEqual(
                    new[]{0x201,0x204,0x207,0x20b,0x20b,0x20c,0x20c,0x208,0x205,0x202}),
                    "All five buttons use their own mouse messages without keyboard or activation messages");
                // X buttons identify the changed button in the high word. The low
                // word always describes the buttons still held after this event.
                Expect(packets.Select(m=>m.WParam.ToInt32()).SequenceEqual(
                    new[]{1,3,0x13,0x10033,0x20073,0x20033,0x10013,3,1,0}),
                    "Mouse packets preserve simultaneous holds and distinguish X1 from X2 on release");
                int center=(window.ClientSize.Height/2<<16) | window.ClientSize.Width/2;
                Expect(packets.All(m=>m.LParam.ToInt32()==center),
                    "Inactive test clicks stay at the private receiver client center");
            }
        }
        static void CheckGameButtonPixels()
        {
            // Match the game's per-monitor window and the helper's unaware UI thread.
            // A saved point exercises the same posting path without moving the real cursor.
            var previous=SetThreadDpiAwarenessContext(new IntPtr(-3));
            if(previous==IntPtr.Zero)throw new Exception("Cannot create a per-monitor receiver");
            try{
                using(var window=new PrivateGame()){
                    window.ClientSize=new Size(800,450);
                    var target=window.Bind();
                    var first=AimSession.FromPoint(target,new Point(241,137),window.ClientSize);
                    var next=AimSession.FromPoint(target,new Point(799,449),window.ClientSize);
                    var sender=new IntPtr(-1);
                    var receiver=SetThreadDpiAwarenessContext(sender);
                    if(receiver==IntPtr.Zero)throw new Exception("Cannot set sender DPI context");
                    try{
                        Expect(target.Post(Keys.LButton,true,first) &&
                            AreDpiAwarenessContextsEqual(GetThreadDpiAwarenessContext(),sender) &&
                            target.Post(Keys.LButton,false,next) &&
                            AreDpiAwarenessContextsEqual(GetThreadDpiAwarenessContext(),sender),
                            "Game DOWN and UP restore the helper DPI context");
                        Expect(target.Post(Keys.LButton,true,next),"The next click accepts a new pixel location");
                        target.ReleasePendingButtons();
                        Expect(AreDpiAwarenessContextsEqual(GetThreadDpiAwarenessContext(),sender),
                            "Pending releases restore the helper DPI context");
                    }finally{SetThreadDpiAwarenessContext(receiver);}
                    Application.DoEvents();
                    int a=(137<<16)|241,b=(449<<16)|799;
                    Expect(!target.Foreground && !window.Visible && window.Messages==4 &&
                        window.Buttons.Select(m=>m.Msg).SequenceEqual(new[]{0x201,0x202,0x201,0x202}) &&
                        window.Buttons.Select(m=>m.LParam.ToInt32()).SequenceEqual(new[]{a,a,b,b}),
                        "Game clicks preserve client pixels through WM_LBUTTONDOWN and UP at "+
                        GetDpiForWindow(window.Handle)+" DPI, received "+
                        string.Join(" ",window.Buttons.Select(m=>(m.LParam.ToInt32()&65535)+","+(m.LParam.ToInt32()>>16))));
                }
            }finally{SetThreadDpiAwarenessContext(previous);}
        }
        static void CheckMouseReceiver()
        {
            using(var m=new MainForm())
            using(var r=new ReceiverForm()){
                Get<Timer>(m,"timer").Stop();
                var p=Profile.Empty();
                p.Start=Keys.XButton1;
                p.Stops.Add(Keys.XButton2);
                p.Pauses.Add(Keys.MButton);
                p.MinPress=p.MaxPress=40;
                p.Rules.Add(new KeyRule{Key=Keys.RButton,Hold=true,Pause=true});
                p.Sequences.Add(new KeySequence{Slot=1,Trigger=Keys.F5,Steps={
                    new SequenceStep{Key=Keys.A,WaitMs=100},new SequenceStep{Key=Keys.LButton,WaitMs=200}}});
                m.Display(p,null);
                var target=Target.ForTest(r.Handle);
                typeof(MainForm).GetField("receiver",Hidden).SetValue(m,r);
                typeof(MainForm).GetField("target",Hidden).SetValue(m,target);
                var held=Get<Label>(r,"held");
                Sample(m,0);
                Expect(m.SampleButton(Keys.XButton1,true,true) &&
                    !m.SampleButton(Keys.XButton1,true,false) && !m.SampleButton(Keys.XButton1,true,true) &&
                    !m.SampleButton(Keys.XButton1,false,true) && m.SampleButton(Keys.XButton1,true,true),
                    "A drag out of the client and back in cannot re-arm the button until physical release");
                m.SampleControls(false,k=>k==Keys.XButton1,5);
                Sample(m,10,Keys.XButton1);
                Sample(m,20);
                Expect(m.TaskbarState==0 && Get<int>(r,"hits")==0,
                    "An X1 press outside the receiver cannot start input when focus returns");
                Sample(m,30,Keys.XButton1);
                Expect(held.Text=="RMB","X1 starts a held right button in the test receiver");
                Sample(m,35,Keys.MButton);
                Expect(held.Text=="—","Middle-button pause releases the held button");
                Sample(m,40);
                Sample(m,189);
                Expect(held.Text=="—","Middle-button release keeps the hold paused through 149 ms");
                Sample(m,190);
                Expect(held.Text=="RMB","Middle-button pause ends at 150 ms");
                Sample(m,200,Keys.F5);
                Sample(m,240);
                Sample(m,340);
                Expect(held.Text.Contains("LMB") && held.Text.Contains("RMB") &&
                    Get<Label[]>(r,"status")[0].Text.Contains("2/2  LMB 누름") &&
                    Get<Label>(r,"recent").Text=="RMB  →  RMB  →  A  →  LMB",
                    "Receiver history and progress follow a mixed keyboard and mouse loop alongside a hold");
                Sample(m,350,Keys.XButton2);
                Expect(held.Text=="—" && m.TaskbarState==0 && !target.Foreground,
                    "X2 stops the mixed sequence and releases both buttons without activating the receiver");
            }
        }
        static void CheckPauseResumeDelay()
        {
            using(var r=new ReceiverForm())
            using(var m=new MainForm()){
                Get<Timer>(m,"timer").Stop();
                var p=Profile.Empty();
                p.Pauses.AddRange(new[]{Keys.X,Keys.LButton});
                p.MinPress=p.MaxPress=40;
                p.Rules.Add(new KeyRule{Key=Keys.D4,Hold=true,Pause=true});
                p.Rules.Add(new KeyRule{Key=Keys.D1,Interval=500,Delay=30,Pause=true});
                p.Rules.Add(new KeyRule{Key=Keys.E,Hold=true});
                p.Sequences.Add(new KeySequence{Slot=1,Trigger=Keys.F5,Steps={
                    new SequenceStep{Key=Keys.A,WaitMs=100},new SequenceStep{Key=Keys.B,WaitMs=100}}});
                m.Display(p,null);
                var target=Target.ForTest(r.Handle);
                typeof(MainForm).GetField("receiver",Hidden).SetValue(m,r);
                typeof(MainForm).GetField("target",Hidden).SetValue(m,target);
                var held=Get<Label>(r,"held");
                Sample(m,0);
                Sample(m,15,Keys.LButton);
                Sample(m,30);
                Sample(m,50,Keys.F1,Keys.F5);
                var run=Get<Engine>(m,"engine");
                Expect(run!=null && run.FourHeld && run.PressCount(Keys.A)==1,"An idle click does not delay a new run");
                Sample(m,90); // A released, B due at 190.
                Sample(m,110,Keys.LButton);
                Expect(held.Text=="E","LMB releases only checked rows and leaves the unchecked hold alone");
                Sample(m,150);
                Sample(m,189);
                Expect(run.PressCount(Keys.B)==0,"The sequence waits the full 100 ms after releasing A");
                Sample(m,190);
                Expect(held.Text.Contains("B") && !run.FourHeld,"B arrives on schedule during the LMB release delay");
                Sample(m,230);
                Sample(m,240);
                Expect(held.Text=="E" && run.FourCount==1,"Checked rows stay paused between clicks");

                // A second click spans the first release's deadline at 300 ms.
                Sample(m,260,Keys.LButton);
                Sample(m,300,Keys.LButton);
                Sample(m,310);
                Sample(m,330);
                Sample(m,370);
                Sample(m,459);
                var progress=run.Progress(p.Sequences[0],459).Value;
                Expect(held.Text=="E" && run.FourCount==1 && run.PressCount(Keys.E)==1 &&
                    !progress.Paused && progress.RemainingMs==11 && run.PressCount(Keys.A)==2,
                    "Only checked rows stay paused through 149 ms after the last LMB release");
                Sample(m,460);
                Expect(run.FourHeld && run.FourCount==2 && run.Progress(p.Sequences[0],460).Value.RemainingMs==10,
                    "The checked hold resumes after 150 ms without changing the sequence deadline");
                Sample(m,470);
                Expect(held.Text.Contains("B") && run.PressCount(Keys.B)==2,"The sequence keeps its original loop timing");
                Sample(m,489);
                Expect(run.PressCount(Keys.D1)==1,"The configured row delay starts after the LMB pause");
                Sample(m,490);
                Expect(run.PressCount(Keys.D1)==2,"The checked repeat resumes after its own additional delay");
                Sample(m,510);
                Sample(m,530);

                Sample(m,560,Keys.LButton);
                Sample(m,580,Keys.LButton,Keys.X);
                Sample(m,600,Keys.X);
                Sample(m,650);
                Sample(m,799);
                Expect(!run.FourHeld && run.FourCount==2,"Releasing LMB first does not shorten the pause while X is held");
                Sample(m,800);
                Expect(run.FourHeld && run.FourCount==3,"The last release across keyboard and mouse starts the 150 ms delay");
                Sample(m,820,Keys.X);
                Sample(m,850);
                Sample(m,870,Keys.F2);
                Expect(!run.Running && held.Text=="—","Stop takes effect during the pause delay");
                Sample(m,890);
                Sample(m,910,Keys.F1);
                run=Get<Engine>(m,"engine");
                Expect(run.FourHeld && !target.Foreground,"A restart does not inherit an old pause delay");
                Sample(m,930,Keys.LButton);
                Sample(m,950);
                m.SampleControls(false,k=>{throw new Exception("Background control poll");},970);
                Sample(m,990);
                Expect(run.FourHeld && run.FourCount==2,"Windowed background input clears the foreground pause delay");
                Sample(m,1010,Keys.F2);
            }
        }
        static void CheckSharedPauseKeys()
        {
            using(var r=new ReceiverForm())
            using(var m=new MainForm()){
                Get<Timer>(m,"timer").Stop();
                var p=Profile.Empty();
                p.Pauses.AddRange(new[]{Keys.X,Keys.W,Keys.LButton});
                p.MinPress=p.MaxPress=40;
                p.Rules.Add(new KeyRule{Key=Keys.D4,Hold=true,Pause=true});
                p.Sequences.Add(new KeySequence{Slot=1,Trigger=Keys.X,Steps={
                    new SequenceStep{Key=Keys.LButton,WaitMs=50},new SequenceStep{Key=Keys.W,WaitMs=100}}});
                p.Sequences.Add(new KeySequence{Slot=2,Trigger=Keys.F3,Steps={
                    new SequenceStep{Key=Keys.A,WaitMs=50}}});
                p.Sequences.Add(new KeySequence{Slot=3,Trigger=Keys.F3,Steps={
                    new SequenceStep{Key=Keys.F3,WaitMs=50}}});
                p.Sequences.Add(new KeySequence{Slot=4,Trigger=Keys.F3,Steps={
                    new SequenceStep{Key=Keys.RButton,WaitMs=50}}});
                m.Display(p,null);
                var target=Target.ForTest(r.Handle);
                typeof(MainForm).GetField("receiver",Hidden).SetValue(m,r);
                typeof(MainForm).GetField("target",Hidden).SetValue(m,target);
                var held=Get<Label>(r,"held");
                Sample(m,0);
                Sample(m,10,Keys.X);
                var run=Get<Engine>(m,"engine");
                Expect(run!=null && run.SequenceOnly && held.Text=="LMB",
                    "A trigger shared with a pause key starts a standalone sequence");
                Sample(m,50,Keys.X,Keys.W);
                Sample(m,100,Keys.X,Keys.W);
                Expect(held.Text=="W" && run.PressCount(Keys.W)==1,
                    "A held pause key can also be a sequence step while the trigger stays down");
                Sample(m,110);
                Sample(m,120,Keys.X);
                Expect(!run.Running && held.Text=="—","The shared trigger toggles off and releases the active step");

                Sample(m,200);
                Sample(m,210,Keys.F1);
                run=Get<Engine>(m,"engine");
                Sample(m,220,Keys.LButton,Keys.X);
                Expect(!run.FourHeld && held.Text=="LMB" && run.SequenceCount==1,
                    "A shared trigger pauses the checked hold but still sends the held mouse button as a step");
                Sample(m,230);
                Sample(m,240,Keys.F3);
                Expect(held.Text.Contains("A") && run.PressCount(Keys.F3)==1 && run.PressCount(Keys.RButton)==1 &&
                    run.SequenceCount==4 && !run.FourHeld,
                    "A shared trigger starts keyboard, same-key and mouse rows during the 150 ms delay");
                Sample(m,250);
                Sample(m,260,Keys.F3);
                Expect(held.Text=="—" && run.SequenceCount==1 && !run.FourHeld,
                    "Toggling off during the pause delay stops all rows sharing the trigger and leaves the other running");
                Sample(m,270,Keys.F2);
                Expect(!run.Running && !target.Foreground,"Stop still ends all input without activating the receiver");
            }
        }
        static void SampleDrag(MainForm m,long now,bool inside,params Keys[] buttons)
        {
            m.SampleControls(true,k=>Profile.IsMouse(k) && m.SampleButton(k,buttons.Contains(k),inside),now);
            Application.DoEvents();
        }
        static void CheckPauseDrag()
        {
            using(var r=new ReceiverForm())
            using(var m=new MainForm()){
                Get<Timer>(m,"timer").Stop();
                var p=Profile.Empty();
                p.Pauses.AddRange(new[]{Keys.LButton,Keys.MButton});
                p.Stops.Add(Keys.XButton1);
                p.Rules.Add(new KeyRule{Key=Keys.D4,Hold=true,Pause=true});
                m.Display(p,null);
                var target=Target.ForTest(r.Handle);
                typeof(MainForm).GetField("receiver",Hidden).SetValue(m,r);
                typeof(MainForm).GetField("target",Hidden).SetValue(m,target);
                Sample(m,0);
                Sample(m,15,Keys.F1);
                var run=Get<Engine>(m,"engine");
                SampleDrag(m,30,true,Keys.LButton);
                Expect(!run.FourHeld,"An in-client left press pauses the held key");
                SampleDrag(m,45,false,Keys.LButton);
                SampleDrag(m,60,true,Keys.LButton);
                SampleDrag(m,1000,true,Keys.LButton);
                SampleDrag(m,1100,false,Keys.LButton);
                SampleDrag(m,3000,false,Keys.LButton);
                Expect(!run.FourHeld && run.FourCount==1,"A missed hit test, re-entry and a long drag outside never resume input");
                SampleDrag(m,3050,false);
                SampleDrag(m,3199,false);
                Expect(!run.FourHeld,"The release outside starts a full pause delay");
                SampleDrag(m,3200,false);
                Expect(run.FourHeld && run.FourCount==2,"The hold resumes 150 ms after the physical release outside");

                SampleDrag(m,3220,false,Keys.LButton,Keys.XButton1);
                SampleDrag(m,3240,true,Keys.LButton,Keys.XButton1);
                Expect(run.FourHeld,"Dragging in from outside cannot trigger a pause or X1 stop");
                SampleDrag(m,3260,true);
                SampleDrag(m,3280,true,Keys.LButton,Keys.MButton);
                SampleDrag(m,3300,false,Keys.MButton);
                SampleDrag(m,3600,false,Keys.MButton);
                Expect(!run.FourHeld && run.FourCount==2,"The second pause button keeps its own hold across the client edge");
                m.SampleControls(false,k=>false,3620);
                Expect(run.FourHeld,"Losing focus cancels a mouse pause for windowed background input");
                SampleDrag(m,3640,true,Keys.MButton);
                SampleDrag(m,3800,true,Keys.MButton);
                Expect(run.FourHeld && run.FourCount==3,"A button already held on focus return stays ignored until release");
                SampleDrag(m,3820,true);
                SampleDrag(m,3840,true,Keys.MButton);
                Expect(!run.FourHeld,"A new press after focus return can pause again");
                SampleDrag(m,3860,true,Keys.XButton1);
                Expect(!run.Running && !target.Foreground,"A fresh in-client X1 still stops the hidden receiver");
            }
        }
        static ReceiverForm OpenReceiver(MainForm form,Target game)
        {
            var front=Target.GetForegroundWindow();
            typeof(MainForm).GetMethod("ShowReceiver",Hidden).Invoke(form,new object[]{null,EventArgs.Empty});
            var receiver=Get<ReceiverForm>(form,"receiver");
            if(receiver==null)throw new Exception("No private receiver");
            Expect(receiver.Visible && receiver.ShowInTaskbar && receiver.Owner==null && !receiver.ContainsFocus &&
                Target.GetForegroundWindow()==front,"The key test opens independently without taking foreground focus");
            receiver.Hide();
            var demo=Get<Target>(form,"target");
            Expect(!form.Visible && !demo.Foreground && demo.Demo && demo.Window==receiver.Handle &&
                Get<Target>(form,"savedGame")==game,"The test session isolates the receiver from the exact saved game");
            return receiver;
        }
        static void CheckSavedGame()
        {
            using(var window=new PrivateGame())
            using(var m=new MainForm()){
                Get<Timer>(m,"timer").Stop();
                // Keep the non-activating receiver outside the desktop until it is
                // hidden. Both the game and the helper are private, invisible forms.
                m.StartPosition=FormStartPosition.Manual;
                m.Location=new Point(SystemInformation.VirtualScreen.Left-m.Width-1000,0);
                if(m.Handle==IntPtr.Zero || m.Visible)throw new Exception("Expected a hidden helper");
                m.Display(TestProfiles.WithRules(),null);
                var game=window.Bind();
                typeof(MainForm).GetField("target",Hidden).SetValue(m,game);
                typeof(MainForm).GetMethod("UpdateView",Hidden).Invoke(m,null);
                var receiver=OpenReceiver(m,game);
                receiver.Close();
                Application.DoEvents();
                Expect(Get<Target>(m,"target")==game && Get<Target>(m,"savedGame")==null &&
                    Get<ReceiverForm>(m,"receiver")==null && m.TaskbarState==0 && window.Messages==0,
                    "Closing an idle receiver restores the same game without activation or input");

                receiver=OpenReceiver(m,game);
                Sample(m,0);
                Sample(m,10,Keys.F1);
                var run=Get<Engine>(m,"engine");
                Expect(run.Running && run.FourHeld && Get<Label>(receiver,"held").Text.Contains("4") &&
                    window.Messages==0,"Only the test receiver gets key messages while the game is saved");
                receiver.Close();
                Application.DoEvents();
                Expect(!run.Running && !run.FourHeld && m.TaskbarState==0 && Get<Target>(m,"target")==game &&
                    Get<Target>(m,"savedGame")==null && Get<ReceiverForm>(m,"receiver")==null && !Get<bool>(m,"sampled"),
                    "Closing a running receiver clears its held key and restores the game idle");
                Sample(m,20,Keys.F1);
                Sample(m,40,Keys.F1);
                Expect(m.TaskbarState==0 && !Get<bool>(m,"noticeError") && window.Messages==0 && !game.Foreground,
                    "A held start key cannot restart input on the restored game");

                receiver=OpenReceiver(m,game);
                Sample(m,60);
                Sample(m,70,Keys.F1);
                receiver.Dispose();
                Sample(m,100);
                Expect(m.TaskbarState==0 && Get<Target>(m,"target")==game && window.Messages==0,
                    "An unexpectedly destroyed receiver restores its saved game exactly once");

                receiver=OpenReceiver(m,game);
                window.Dispose();
                receiver.Close();
                Application.DoEvents();
                Expect(!game.Valid && Get<Target>(m,"target")==null && Get<Target>(m,"savedGame")==null &&
                    !Get<Button>(m,"run").Enabled && window.Messages==0,
                    "A closed saved game is never restored or replaced by another window");
            }
        }
        static void Check()
        {
            using(var m=new MainForm())
            using(var r=new ReceiverForm()){
                Get<Timer>(m,"timer").Stop();
                var p=TestProfiles.WithRules();
                p.MinPress=p.MaxPress=40;
                p.Sequences.Add(new KeySequence{Slot=1,Trigger=Keys.F5,Steps={
                    new SequenceStep{Key=Keys.A,WaitMs=300},new SequenceStep{Key=Keys.B,WaitMs=500}}});
                p.Sequences.Add(new KeySequence{Slot=2,Trigger=Keys.F6,Type=2,Steps={
                    new SequenceStep{Key=Keys.C,WaitMs=250},new SequenceStep{Key=Keys.D,WaitMs=400}}});
                p.Sequences.Add(new KeySequence{Slot=4,Trigger=Keys.F7,Steps={
                    new SequenceStep{Key=Keys.Q,WaitMs=200},new SequenceStep{Key=Keys.R,WaitMs=600}}});
                m.Display(p,null);
                var t=Target.ForTest(r.Handle);
                typeof(MainForm).GetField("receiver",Hidden).SetValue(m,r);
                typeof(MainForm).GetField("target",Hidden).SetValue(m,t);
                Sample(m,0);
                var trigger=Get<Label[]>(r,"trigger");
                var preview=Get<Label[]>(r,"preview");
                var status=Get<Label[]>(r,"status");
                var held=Get<Label>(r,"held");
                Expect(Get<Button>(m,"demo").Text=="테스트" && r.Text=="테스트" && t.Name=="테스트" &&
                    Get<Label>(m,"meter").Text.Contains("테스트"),"Test button, receiver title and main status use the same name");
                Expect(trigger[0].Text=="F5" && preview[0].Text=="A · 300 ms  →  B · 500 ms" && status[0].Text=="준비",
                    "Receiver shows trigger, waits and step order before start");
                Expect(trigger[1].Text=="F6" && preview[1].Text.Contains("C · 250") && status[1].Text=="해제" &&
                    status[2].Text=="미지정" && trigger[3].Text=="F7","Disabled and sparse rows stay in place");
                Sample(m,10,Keys.F5);
                Expect(held.Text=="A" && status[0].Text.Contains("1/2  A 누름"),"Receiver step 1 matches actual key-down before main refresh");
                Sample(m,50);
                Expect(held.Text=="—" && status[0].Text.Contains("2/2  B") && status[0].Text.Contains("300 ms"),"Wait starts at key-up");
                Sample(m,150,Keys.X);
                Expect(status[0].Text.Contains("반복 중") && status[0].Text.Contains("200 ms"),
                    "A standalone sequence keeps counting down while X is held");
                Sample(m,349,Keys.X);
                Expect(status[0].Text.Contains("1 ms") && held.Text=="—","X does not shorten or freeze the wait");
                Sample(m,350,Keys.X,Keys.F7);
                Expect(status[0].Text.Contains("2/2  B 누름") && status[3].Text.Contains("1/2  Q 누름") &&
                    held.Text.Contains("B") && held.Text.Contains("Q"),"A second loop starts as the first advances while X is held");
                Sample(m,390);
                Sample(m,590);
                Expect(status[0].Text.Contains("1/2  A") && status[0].Text.Contains("300 ms") &&
                    status[3].Text.Contains("2/2  R 누름") && Get<Label>(r,"recent").Text=="A  →  B  →  Q  →  R",
                    "Receiver shows the loop boundary, independent step and recent key order");
                Sample(m,600,Keys.F7);
                Expect(status[3].Text=="준비" && status[0].Text.Contains("반복 중"),"Toggling a row off clears only its own progress");
                m.SampleControls(false,k=>k==Keys.F2,610);
                Application.DoEvents();
                Expect(status[0].Text.Contains("반복 중") && Get<Engine>(m,"engine").Running,
                    "A standalone sequence ignores F2 outside the receiver");
                Sample(m,620);Sample(m,630,Keys.F2);
                Expect(status[0].Text=="준비" && held.Text=="—","F2 in the receiver clears progress and releases the keys");
                Get<Choice[]>(m,"modes")[0].SelectedIndex=1;
                Expect(status[0].Text=="해제" && preview[0].Text.Contains("B"),"Receiver reflects editor changes without reopening");
                Get<KeyField[]>(m,"triggers")[0].Value=Keys.None;
                typeof(MainForm).GetMethod("Changed",Hidden).Invoke(m,new object[]{null,EventArgs.Empty});
                Expect(status[0].Text=="미지정" && Get<Label>(r,"hint").Text.Contains("설정"),"Invalid settings never show an obsolete sequence");
                r.ShowSequences(TestProfiles.WithRules(),null,0);
                Expect(status.All(label=>label.Text=="미지정") && Get<Label>(r,"hint").Text.Contains("지정"),"No sequences show an empty setup hint");
                Expect(!t.Foreground,"Receiver did not take focus");
            }
        }
        static void CheckExample()
        {
            string file=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","ini","연속키예제.ini"));
            if(!File.Exists(file))return;
            using(var m=new MainForm())
            using(var r=new ReceiverForm()){
                Get<Timer>(m,"timer").Stop();
                var p=Profile.Read(file);
                m.Display(p,file);
                var t=Target.ForTest(r.Handle);
                typeof(MainForm).GetField("receiver",Hidden).SetValue(m,r);
                typeof(MainForm).GetField("target",Hidden).SetValue(m,t);
                Sample(m,0);
                var rows=p.SequenceRows();
                var status=Get<Label[]>(r,"status");
                var preview=Get<Label[]>(r,"preview");
                Expect(rows[0].Trigger==Keys.F5 && rows[0].Steps.Count==16 && status[0].Text=="준비" &&
                    rows[1].Trigger==Keys.F6 && rows[1].Steps.Count==2 && status[1].Text=="해제" &&
                    rows[2].Trigger==Keys.F7 && rows[2].Steps.Count==32 && status[2].Text=="해제" && rows[3]==null,
                    "The packaged example has a 16-step repeat, a short disabled row and a full disabled row");
                Expect(preview[0].AutoEllipsis && preview[2].Text==SequenceDialog.Preview(rows[2].Steps),
                    "A long preview retains the complete 32-step text");
                var example=m.ReadEditor();
                Expect(example.StartKeys.SequenceEqual(new[]{Keys.F1,Keys.XButton1}) &&
                    example.Stops.SequenceEqual(new[]{Keys.F2,Keys.XButton2}) &&
                    example.Rules.Count==5 && example.DisabledRules.Any(s=>s.Slot==6 && s.Key==Keys.LButton),
                    "The example keeps T free for manual return, adds X1/X2 and leaves LMB disabled");
                long now=10;
                Sample(m,now,Keys.F5);
                var steps=rows[0].Steps;
                for(int i=0;i<steps.Count;i++){
                    if(!status[0].Text.Contains((i+1)+"/16  "+Profile.KeyName(steps[i].Key)+" 누름"))
                        throw new Exception("Incorrect example step "+(i+1));
                    if(i==2 || i==7){
                        string button=i==2 ? "MMB" : "RMB";
                        Expect(Get<Label>(r,"held").Text==button && steps[i].WaitMs==(i==2 ? 200 : 600),
                            "The mixed F5 example delivers "+button+" at step "+(i+1));
                        if(i==7)Draw(r);
                    }
                    Sample(m,now+=p.MaxPress);
                    Sample(m,now+=steps[i].WaitMs);
                }
                Expect(status[0].Text.Contains("1/16  A 누름") && status[1].Text=="해제" && status[2].Text=="해제",
                    "The full example runs all 16 steps and loops without starting the disabled rows");
                Sample(m,now+10,Keys.F5);
                Expect(status[0].Text=="준비" && !t.Foreground,"F5 stops example playback without activating a live window");
                Sample(m,now+20,Keys.XButton1);
                var run=Get<Engine>(m,"engine");
                Expect(run.Running && run.FourHeld && run.Count==5 && run.PressCount(Keys.LButton)==0,
                    "X1 starts only the five keyboard actions in the example");
                Sample(m,now+30,Keys.XButton2);
                Expect(!run.Running && Get<Label>(r,"held").Text=="—" && !t.Foreground,
                    "X2 stops the example and releases all buttons and keys");
            }
        }
        [STAThread] public static int Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try{Check();CheckExample();CheckSavedGame();CheckButtonMessages();CheckGameButtonPixels();CheckMouseReceiver();CheckPauseResumeDelay();CheckSharedPauseKeys();CheckPauseDrag();return 0;}
            catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}
