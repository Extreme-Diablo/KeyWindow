using System;
using System.Drawing;
using System.Windows.Forms;
using System.Reflection;
using System.Linq;
using System.IO;
using System.Collections.Generic;
namespace KeyWindow
{
    internal class FormTests
    {
        static readonly BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        static T Get<T>(object obj,string name){return (T)obj.GetType().GetField(name,Private).GetValue(obj);}
        static void Draw(Form f,string name)
        {
            typeof(Control).GetMethod("CreateControl",Private,null,new Type[]{typeof(bool)},null).Invoke(f,new object[]{true});
            f.PerformLayout();
            using(var bitmap=new Bitmap(f.Width,f.Height)){
                f.DrawToBitmap(bitmap,new Rectangle(0,0,bitmap.Width,bitmap.Height));
                bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name+".png"));
            }
        }
        static void Expect(bool value,string message)
        {
            if(!value)throw new Exception(message);
            Console.WriteLine("PASS "+message);
        }
        static void Bind(MainForm m,ReceiverForm r)
        {
            typeof(MainForm).GetField("target",Private).SetValue(m,Target.ForTest(r.Handle));
            typeof(MainForm).GetMethod("UpdateView",Private).Invoke(m,null);
        }
        static void Sample(MainForm m,long time,bool fg,params Keys[] keys)
        {
            m.SampleControls(fg,k=>keys.Contains(k),time);
            Application.DoEvents();
        }
        static void Assign(KeyField field,Keys key)
        {
            typeof(KeyField).GetMethod("OnMouseDown",Private).Invoke(field,new object[]{new MouseEventArgs(MouseButtons.Left,1,5,5,0)});
            var msg=Message.Create(field.Handle,0x100,new IntPtr((int)key),new IntPtr(1));
            if(!field.PreProcessMessage(ref msg))throw new Exception("Key not handled "+key);
        }
        static string Held(ReceiverForm r){return Get<Label>(r,"held").Text;}
        static void RejectDuplicate(KeyField field,Keys key,Label notice,string description)
        {
            var before=field.Value;
            notice.Text="";
            Assign(field,key);
            Expect(field.Value==before && notice.Text.Contains("중복") && notice.Text.Contains(Profile.KeyName(key)),description);
        }
        static void TestExtraStartsAndDuplicates()
        {
            string file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Starts-"+Guid.NewGuid().ToString("N")+".ini");
            try{
                using(var m=new MainForm())
                using(var receiver=new ReceiverForm()){
                    Get<Timer>(m,"timer").Stop();
                    var profile=Profile.Default();
                    profile.Sequences.Add(new KeySequence{Slot=1,Trigger=Keys.F5,Steps={
                        new SequenceStep{Key=Keys.A,WaitMs=100},new SequenceStep{Key=Keys.B,WaitMs=200}}});
                    profile.Sequences.Add(new KeySequence{Slot=2,Trigger=Keys.F6,Steps={new SequenceStep{Key=Keys.C,WaitMs=300}}});
                    m.Display(profile,null);
                    var extra=Get<KeyField[]>(m,"extraStarts");
                    var assigned=new[]{Keys.F8,Keys.F9,Keys.F10,Keys.F11};
                    Expect(extra.Length==4,"Four additional start key fields");
                    for(int i=0;i<assigned.Length;i++)Assign(extra[i],assigned[i]);
                    Expect(m.ReadEditor().ExtraStarts.SequenceEqual(assigned),"Direct assignment of four distinct additional starts");
                    m.WriteFile(file);
                    m.Display(Profile.Empty(),null);
                    m.Display(Profile.Read(file),file);
                    Expect(extra.Select(k=>k.Value).SequenceEqual(assigned) &&
                        m.ReadEditor().StartKeys.SequenceEqual(new[]{Keys.F1}.Concat(assigned)),"All five starts restored after INI reload");
                    var start=Get<KeyField>(m,"start");
                    var stops=Get<KeyField[]>(m,"stops");
                    var pauses=Get<KeyField[]>(m,"pauses");
                    var rules=Get<RuleRow[]>(m,"rules");
                    var triggers=Get<KeyField[]>(m,"triggers");
                    var note=Get<Label>(m,"meter");
                    RejectDuplicate(start,Keys.F2,note,"Primary start rejects an existing stop");
                    RejectDuplicate(extra[1],Keys.F8,note,"Additional start rejects another additional start");
                    RejectDuplicate(extra[3],Keys.F1,note,"Additional start rejects primary start");
                    RejectDuplicate(stops[0],Keys.X,note,"Stop rejects pause");
                    RejectDuplicate(pauses[0],Keys.D4,note,"Pause rejects a held action");
                    RejectDuplicate(rules[0].Key,Keys.F5,note,"Action rejects a sequence trigger");
                    RejectDuplicate(rules[1].Key,Keys.D1,note,"Action rejects another action");
                    RejectDuplicate(triggers[0],Keys.F10,note,"Sequence trigger rejects an additional start");
                    RejectDuplicate(triggers[0],Keys.F6,note,"Sequence trigger rejects another trigger");
                    RejectDuplicate(stops[1],Keys.B,note,"Stop rejects a sequence step");
                    Expect(!Get<bool>(m,"dirty"),"Rejected assignments leave the saved profile unmodified");

                    var first=m.ReadEditor().Sequences[0];
                    var find=typeof(MainForm).GetMethod("KeyConflict",Private);
                    using(var d=new SequenceDialog(1,first.Trigger,first.Steps,
                        (key,step)=>(string)find.Invoke(m,new object[]{key,triggers[0],step,0}))){
                        var trigger=Get<KeyField>(d,"trigger");
                        var message=Get<Label>(d,"message");
                        d.AddLine(Keys.None,75);
                        var steps=Get<Panel>(d,"rows").Controls.OfType<KeyField>().OrderBy(c=>c.Top).ToArray();
                        RejectDuplicate(trigger,Keys.A,message,"Dialog trigger rejects its own step");
                        RejectDuplicate(trigger,Keys.C,message,"Dialog trigger rejects another sequence's step");
                        RejectDuplicate(trigger,Keys.D4,message,"Dialog trigger rejects a regular action");
                        RejectDuplicate(trigger,Keys.F6,message,"Dialog trigger rejects another trigger");
                        RejectDuplicate(steps[0],Keys.F5,message,"First step rejects its own trigger");
                        RejectDuplicate(steps[1],Keys.F6,message,"Second step rejects another trigger");
                        RejectDuplicate(steps[2],Keys.F11,message,"Added step rejects an additional start");
                        RejectDuplicate(steps[2],Keys.F2,message,"Added step rejects a stop");
                        RejectDuplicate(steps[2],Keys.W,message,"Added step rejects a pause");
                        Assign(steps[2],Keys.D4);
                        Expect(d.ReadSequence().Steps.Last().Key==Keys.D4,"Sequence step may reuse an active regular action");
                        Assign(steps[2],Keys.A);
                        var sequence=d.ReadSequence();
                        Expect(sequence.Trigger==Keys.F5 && sequence.Steps.Select(s=>s.Key).SequenceEqual(new[]{Keys.A,Keys.B,Keys.A})
                            && sequence.Steps.Last().WaitMs==75,"A-B-A repeated output steps accepted with their own waits");
                    }
                    Bind(m,receiver);
                    long now=0;
                    foreach(Keys key in assigned){
                        Sample(m,now,true);
                        Sample(m,now+20,true,key);
                        var engine=Get<Engine>(m,"engine");
                        Expect(engine!=null && engine.Running && engine.FourHeld && Held(receiver).Contains("4"),key+" starts the normal run");
                        Sample(m,now+40,true,Keys.F2);
                        Expect(!engine.Running && Held(receiver)=="—",key+" run releases all keys on a foreground stop");
                        now+=200;
                    }
                }
            }finally{if(File.Exists(file))File.Delete(file);}
        }
        static void RunTests()
        {
            using(var m=new MainForm())
            using(var receiver=new ReceiverForm())
            {
                Get<Timer>(m,"timer").Stop();
                Draw(m,"initial");
                var rows=Get<RuleRow[]>(m,"rules");
                Expect(m.Text=="운석낙하" && rows.Length==9 && rows[3].Type.SelectedItem.ToString()=="누르고있기","Default title, nine keyboard rows and D4 hold");
                Expect(!Get<Button>(m,"run").Enabled,"Cannot run without binding");
                Bind(m,receiver);
                Sample(m,0,false,Keys.F1);
                Expect(Get<Engine>(m,"engine")==null,"Start ignored outside target");
                Sample(m,1,true);Sample(m,2,true,Keys.F1);
                var engine=Get<Engine>(m,"engine");
                Expect(engine.Running && engine.Count==5 && Get<AimSession>(m,"aim")==null,"F1 starts demo and no cursor adjustment");
                Sample(m,120,false,Keys.X,Keys.T,Keys.W);
                Expect(engine.Running && Held(receiver)=="4" && engine.FourCount==1,"D4 held through other app keys");
                Sample(m,135,true,Keys.W);
                Expect(Held(receiver)=="—","Pause releases");
                Sample(m,150,true);
                Sample(m,260,true);
                Expect(Held(receiver)=="4" && engine.FourCount==2,"Resume D4");
                Sample(m,270,false,Keys.F2);
                Expect(engine.Running && Held(receiver)=="4","F2 in another app leaves the run and held key intact");
                Sample(m,275,true,Keys.F2);Sample(m,280,true,Keys.F2);
                Expect(engine.Running && Held(receiver)=="4","F2 held across focus return cannot stop the run");
                Sample(m,285,true);Sample(m,290,true,Keys.F2);
                Expect(!engine.Running && Held(receiver)=="—","A fresh F2 press in the target releases all keys");
                Sample(m,300,true);Sample(m,315,true,Keys.F1);Sample(m,330,true,Keys.T);
                Expect(!Get<Engine>(m,"engine").Running && Held(receiver)=="—","Other stop works in target");
                m.Display(Profile.Empty(),null);
                var start=Get<KeyField>(m,"start");
                Assign(start,Keys.F7);
                Assign(Get<KeyField[]>(m,"stops")[0],Keys.F8);
                Assign(Get<KeyField[]>(m,"pauses")[0],Keys.Tab);
                Assign(rows[0].Key,Keys.F2);
                rows[0].Type.SelectedIndex=1;
                Assign(rows[3].Key,Keys.Delete);
                rows[3].Interval.Text="231";
                rows[3].Type.SelectedIndex=2;
                Get<CheckBox>(m,"random").Checked=false;
                var p=m.ReadEditor();
                Expect(p.Start==Keys.F7 && p.Stops.Single()==Keys.F8 && p.Pauses.Single()==Keys.Tab && p.Rules.Single().Key==Keys.F2 && p.DisabledRules.Single().Key==Keys.Delete,"Capture function keys, Tab and Delete, reassign F2, disabled row");
                p.MinPress=p.MaxPress=30;
                p.Sequences.Add(new KeySequence{Slot=1,Trigger=Keys.F5,Type=0,Steps={new SequenceStep{Key=Keys.A,WaitMs=100},new SequenceStep{Key=Keys.B,WaitMs=200}}});
                p.Sequences.Add(new KeySequence{Slot=2,Trigger=Keys.F6,Type=0,Steps={new SequenceStep{Key=Keys.C,WaitMs=20}}});
                p.Sequences.Add(new KeySequence{Slot=3,Trigger=Keys.F9,Type=2,Steps={new SequenceStep{Key=Keys.D,WaitMs=10}}});
                m.Display(p,null);
                string file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"테스트.연속키.ini");
                m.WriteFile(file);
                // Even a profile that previously opted in must ignore triggers outside the target.
                File.AppendAllText(file,"BackgroundTriggers=1\r\n",System.Text.Encoding.Unicode);
                m.Display(Profile.Read(file),file);
                File.Delete(file);
                p=m.ReadEditor();
                Expect(m.Text=="테스트.연속키" && p.DisabledRules.Single().Slot==4 && p.DisabledRules.Single().Interval==231 && p.Sequences.Select(s=>s.Type).SequenceEqual(new[]{0,0,2}),"Save, reopen, exact stem, disabled rows and two sequence modes");
                var modes=Get<Choice[]>(m,"modes");
                Expect(modes.All(c=>c.Items.Cast<string>().SequenceEqual(new[]{"반복","해제"})) && modes[2].SelectedIndex==1 &&
                    rows.All(r=>r.Type.Items.Count==3),"Only sequence rows have two choices, general rows keep three");
                modes[0].SelectedIndex=1;
                Expect(m.ReadEditor().Sequences[0].Type==2 && m.ReadEditor().Sequences[0].Steps.Count==2,"Disabling preserves sequence definition");
                modes[0].SelectedIndex=0;
                using(var d=new SequenceDialog(1,p.Sequences[0].Trigger,p.Sequences[0].Steps)){
                    Draw(d,"sequence");
                    d.AddLine(Keys.Space,0);
                    Expect(d.ReadSequence().Steps.Last().Key==Keys.Space && d.ReadSequence().Steps[1].WaitMs==200,"Sequence editor round trip");
                }
                Bind(m,receiver);Draw(m,"ready");
                Sample(m,400,true);Sample(m,415,true,Keys.F9);
                Expect(Get<Engine>(m,"engine")==null,"Disabled sequence does not start");
                Sample(m,420,true,Keys.F5);Sample(m,435,true,Keys.F5);
                engine=Get<Engine>(m,"engine");
                Expect(engine.SequenceOnly && Held(receiver)=="A","Standalone on press, no repeat while trigger remains down");
                Sample(m,450,true);Sample(m,549,true);
                Expect(Held(receiver)=="—","Wait begins after key-up");
                Sample(m,550,true);
                Expect(Held(receiver)=="B","Second step after wait");
                Sample(m,551,true,Keys.F5);
                Expect(!engine.Running && Held(receiver)=="—","Press again stops standalone sequence");
                Sample(m,580,true,Keys.F6);
                Expect(Held(receiver)=="C","Second toggle starts sequence");
                Sample(m,590,true);
                Expect(Held(receiver)=="C" && Get<Engine>(m,"engine").Running,"Releasing the trigger does not end repetition");
                Sample(m,595,true,Keys.F6);
                Expect(Held(receiver)=="—" && !Get<Engine>(m,"engine").Running,"Next press of second toggle stops its cycle");
                Sample(m,600,true,Keys.F7);
                Sample(m,615,true,Keys.F5);
                engine=Get<Engine>(m,"engine");
                Expect(engine.Running && !engine.SequenceOnly && engine.SequenceCount==1 && Held(receiver).Contains("F2") && Held(receiver).Contains("A"),"Reassigned start and sequence run together");
                Draw(m,"running");
                Sample(m,630,false);Sample(m,645,false,Keys.F5,Keys.F2);
                Expect(engine.Running && engine.SequenceCount==1,"Typing in another app cannot toggle off an active sequence");
                Sample(m,660,false,Keys.F8);
                Expect(engine.Running && engine.SequenceCount==1 && Held(receiver).Contains("F2"),
                    "A custom stop key in another app cannot stop regular input or a sequence");
                Sample(m,665,true,Keys.F8);Sample(m,670,true,Keys.F8);
                Expect(engine.Running && engine.SequenceCount==1,"Held custom stop stays ignored after focus returns");
                Sample(m,675,true);Sample(m,680,true,Keys.F8);
                Expect(!engine.Running && Held(receiver)=="—","Custom stop releases all on a fresh foreground press");
                Sample(m,685,true);Sample(m,690,true,Keys.F7);
                engine=Get<Engine>(m,"engine");
                Sample(m,695,false);Sample(m,700,false,Keys.F6);
                Expect(engine.Running && engine.SequenceCount==0,"A trigger in another app cannot start a sequence during normal input");
                Sample(m,705,true,Keys.F6);Sample(m,710,true,Keys.F6);
                Expect(engine.SequenceCount==0,"A trigger held across focus return must be released first");
                Sample(m,715,true);Sample(m,720,true,Keys.F6);
                Expect(engine.SequenceCount==1 && Held(receiver).Contains("C"),"A fresh trigger in the target starts the sequence");
                Sample(m,725,false);Sample(m,750,false,Keys.F6);Sample(m,770,false,Keys.F6);
                Expect(engine.SequenceCount==1 && engine.PressCount(Keys.C)==2,"The sequence keeps repeating while its trigger is pressed in another app");
                Sample(m,775,true,Keys.F6);Sample(m,780,true,Keys.F6);
                Expect(engine.SequenceCount==1,"A trigger held on focus return cannot toggle off the sequence");
                Sample(m,785,true);Sample(m,790,true,Keys.F6);
                Expect(engine.Running && engine.SequenceCount==0 && Held(receiver)=="F2","A fresh trigger in the target stops only the sequence");
                Sample(m,795,true,Keys.F8);
                Sample(m,800,true);Sample(m,815,true,Keys.F5);
                engine=Get<Engine>(m,"engine");
                Sample(m,830,true,Keys.F7);
                Expect(!engine.SequenceOnly && engine.SequenceCount==1 && Held(receiver).Contains("F2") && Held(receiver).Contains("A"),"Start normal rules during an active sequence");
                Sample(m,850,true,Keys.F8);
                Expect(Held(receiver)=="—","Combined stop after starting the sequence first");
                Expect(!Get<Target>(m,"target").Foreground,"Test receiver never activated");
                p.Start=Keys.Oem3;
                p.Stops.Add(p.Start);
                m.Display(p,null);Bind(m,receiver);
                Sample(m,900,true);Sample(m,920,true,Keys.Oem3);Sample(m,940,true,Keys.Oem3);
                Expect(Get<Engine>(m,"engine").Running,"Shared start/stop key starts without auto-stop while held");
                Sample(m,950,false);Sample(m,960,false,Keys.Oem3);
                Sample(m,970,true,Keys.Oem3);Sample(m,990,true,Keys.Oem3);
                Expect(Get<Engine>(m,"engine").Running && Held(receiver).Contains("F2"),
                    "Shared start/stop key held from another app cannot stop the run");
                Sample(m,1005,true);Sample(m,1020,true,Keys.Oem3);
                Expect(!Get<Engine>(m,"engine").Running && Held(receiver)=="—","Shared start/stop key stops on the next press");
            }
        }
        [STAThread] public static int Main()
        {
            try{
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                RunTests();
                TestExtraStartsAndDuplicates();
                return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}
