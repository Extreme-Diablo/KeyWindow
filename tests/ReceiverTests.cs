using System;
using System.Drawing;
using System.Windows.Forms;
using System.Reflection;
using System.Linq;
using System.IO;

namespace KeyWindow
{
    internal class ReceiverTests
    {
        const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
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
            internal PrivateGame()
            {
                Text="디아블로 IV";
                ShowInTaskbar=false;
            }
            protected override void WndProc(ref Message m)
            {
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
        static ReceiverForm OpenReceiver(MainForm form,Target game)
        {
            typeof(MainForm).GetMethod("ShowReceiver",Hidden).Invoke(form,new object[]{null,EventArgs.Empty});
            var receiver=Get<ReceiverForm>(form,"receiver");
            if(receiver==null)throw new Exception("No private receiver");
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
                string frozen=status[0].Text;
                Sample(m,700,Keys.X);
                Expect(frozen.Contains("일시정지") && frozen.Contains("200 ms") && frozen==status[0].Text,
                    "Paused receiver freezes the remaining time");
                Sample(m,750);
                Sample(m,900);
                Expect(status[0].Text.Contains("50 ms") && !status[0].Text.Contains("일시정지"),"Resume preserves remaining wait");
                Sample(m,950,Keys.F7);
                Expect(status[0].Text.Contains("2/2  B 누름") && status[3].Text.Contains("1/2  Q 누름") &&
                    held.Text.Contains("B") && held.Text.Contains("Q"),"Two simultaneous sequence indicators match received keys");
                Sample(m,990);
                Sample(m,1190);
                Expect(status[0].Text.Contains("1/2  A") && status[0].Text.Contains("300 ms") &&
                    status[3].Text.Contains("2/2  R 누름") && Get<Label>(r,"recent").Text=="A  →  B  →  Q  →  R",
                    "Receiver shows the loop boundary, independent step and recent key order");
                Sample(m,1200,Keys.F7);
                Expect(status[3].Text=="준비" && status[0].Text.Contains("반복 중"),"Toggling a row off clears only its own progress");
                m.SampleControls(false,k=>k==Keys.F2,1210);
                Application.DoEvents();
                Expect(status[0].Text.Contains("반복 중") && Get<Engine>(m,"engine").Running,
                    "A standalone sequence ignores F2 outside the receiver");
                Sample(m,1220);Sample(m,1230,Keys.F2);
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
            string file=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","ini","연속키 예제.ini"));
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
                long now=10;
                Sample(m,now,Keys.F5);
                var steps=rows[0].Steps;
                for(int i=0;i<steps.Count;i++){
                    if(!status[0].Text.Contains((i+1)+"/16  "+Profile.KeyName(steps[i].Key)+" 누름"))
                        throw new Exception("Incorrect example step "+(i+1));
                    if(i==7)Draw(r);
                    Sample(m,now+=p.MaxPress);
                    Sample(m,now+=steps[i].WaitMs);
                }
                Expect(status[0].Text.Contains("1/16  A 누름") && status[1].Text=="해제" && status[2].Text=="해제",
                    "The full example runs all 16 steps and loops without starting the disabled rows");
                Sample(m,now+10,Keys.F5);
                Expect(status[0].Text=="준비" && !t.Foreground,"F5 stops example playback without activating a live window");
            }
        }
        [STAThread] public static int Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try{Check();CheckExample();CheckSavedGame();return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}
