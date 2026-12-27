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
        static void Check()
        {
            using(var m=new MainForm())
            using(var r=new ReceiverForm()){
                Get<Timer>(m,"timer").Stop();
                var p=Profile.Default();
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
                Draw(r);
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
                r.ShowSequences(Profile.Default(),null,0);
                Expect(status.All(label=>label.Text=="미지정") && Get<Label>(r,"hint").Text.Contains("지정"),"No sequences show an empty setup hint");
                Expect(!t.Foreground,"Receiver did not take focus");
            }
        }
        [STAThread] public static int Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try{Check();return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}
