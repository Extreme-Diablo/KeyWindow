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
        static void MouseDown(KeyField field,MouseButtons button,int x=5)
        {
            typeof(KeyField).GetMethod("OnMouseDown",Private).Invoke(field,new object[]{new MouseEventArgs(button,1,x,5,0)});
        }
        static void Assign(KeyField field,Keys key)
        {
            MouseDown(field,MouseButtons.Left);
            var msg=Message.Create(field.Handle,0x100,new IntPtr((int)key),new IntPtr(1));
            if(!field.PreProcessMessage(ref msg))throw new Exception("Key not handled "+key);
        }
        static void KeyDown(KeyField field,Keys key,bool repeat=false)
        {
            // Supply keyData directly so physical modifier keys cannot affect the test.
            var msg=Message.Create(field.Handle,0x100,new IntPtr((int)(key&Keys.KeyCode)),new IntPtr(repeat ? 0x40000001 : 1));
            typeof(KeyField).GetMethod("ProcessCmdKey",Private).Invoke(field,new object[]{msg,key});
        }
        static void TestKeyboardCapture()
        {
            using(var m=new MainForm()){
                Get<Timer>(m,"timer").Stop();
                var start=Get<KeyField>(m,"start");
                foreach(var arrow in new[]{Keys.Left,Keys.Right}){
                    KeyDown(start,Keys.LWin);
                    KeyDown(start,Keys.Shift|Keys.ShiftKey);
                    KeyDown(start,Keys.Shift|arrow);
                    Expect(start.Value==Keys.F1 && !start.Armed && !Get<bool>(m,"dirty"),
                        "Win+Shift+"+arrow+" leaves the start key and saved state unchanged");
                    KeyDown(start,Keys.Shift|Keys.ShiftKey);
                    KeyDown(start,Keys.Shift|Keys.LWin);
                    KeyDown(start,Keys.Shift|arrow);
                    Expect(start.Value==Keys.F1 && !start.Armed && !Get<bool>(m,"dirty"),
                        "Shift+Win+"+arrow+" also leaves the start key unchanged");
                }
                foreach(var key in new[]{Keys.LWin,Keys.RWin,Keys.A,Keys.F7,Keys.Delete,Keys.Left,
                    Keys.Enter,Keys.Space,Keys.Control|Keys.Enter,Keys.Shift|Keys.Space}){
                    KeyDown(start,key);
                    Expect(start.Value==Keys.F1 && !start.Armed && !Get<bool>(m,"dirty"),
                        "An unarmed start field ignores "+key+" without modifying the profile");
                }
                MouseDown(start,MouseButtons.Left);
                typeof(KeyField).GetMethod("OnLostFocus",Private).Invoke(start,new object[]{EventArgs.Empty});
                KeyDown(start,Keys.LWin);
                Expect(!start.Armed && start.Value==Keys.F1 && !Get<bool>(m,"dirty"),"Focus loss cancels keyboard capture");
                MouseDown(start,MouseButtons.Left);
                KeyDown(start,Keys.LWin);
                KeyDown(start,Keys.B);
                Expect(!start.Armed && start.Value==Keys.LWin && Get<bool>(m,"dirty"),"An explicit click permits one Windows key assignment");
                foreach(var key in new[]{Keys.Enter,Keys.Space}){
                    var before=start.Value;
                    MouseDown(start,MouseButtons.Left);
                    KeyDown(start,key,true);
                    Expect(start.Armed && start.Value==before,"A repeated "+key+" cannot satisfy a new capture");
                    KeyDown(start,key);
                    KeyDown(start,Keys.RWin);
                    Expect(!start.Armed && start.Value==key,"A click permits one explicit "+key+" assignment");
                }
                Assign(start,Keys.F1);
                Expect(!Get<bool>(m,"dirty") && !m.Visible,"Restoring F1 leaves the hidden editor clean");
            }
        }
        static void TestMouseFields()
        {
            using(var host=new Form()){
                var field=new KeyField(host,"마우스",0,0,120,30);
                var target=Target.ForTest(field.Handle);
                foreach(var button in new[]{Keys.LButton,Keys.RButton,Keys.MButton,Keys.XButton1,Keys.XButton2}){
                    field.Value=Keys.None;
                    target.Post(Keys.LButton,true);
                    target.Post(Keys.LButton,false);
                    target.Post(button,true);
                    target.Post(button,false);
                    Application.DoEvents();
                    Expect(field.Value==button && !target.Foreground,
                        "WinForms handles both clicks in the key field for "+Profile.KeyName(button));
                }
            }
            using(var m=new MainForm()){
                Get<Timer>(m,"timer").Stop();
                var field=Get<RuleRow[]>(m,"rules")[0].Key;
                MouseDown(field,MouseButtons.XButton1);
                MouseDown(field,MouseButtons.Left);
                MouseDown(field,MouseButtons.Middle,-1);
                Expect(field.Value==Keys.None && !Get<bool>(m,"dirty"),"Arming and clicks outside the key field do not assign a button");
                MouseDown(field,MouseButtons.Right);
                Expect(field.Value==Keys.RButton && field.Text=="RMB" && m.ReadEditor().Rules.Single().Key==Keys.RButton,
                    "Right click in an armed action field binds RMB");
                var start=Get<KeyField>(m,"start");
                MouseDown(start,MouseButtons.Left);
                MouseDown(start,MouseButtons.Right);
                Expect(start.Value==Keys.F1 && Get<Label>(m,"meter").Text.Contains("중복"),
                    "A duplicate mouse button is rejected without clearing the previous key");
                MouseDown(field,MouseButtons.Right);
                Expect(field.Value==Keys.None,"Right click outside capture mode still clears an assignment");
                MouseDown(field,MouseButtons.Left);
                MouseDown(field,MouseButtons.Left);
                Expect(field.Value==Keys.LButton,"A second left click binds LMB");
                MouseDown(field,MouseButtons.Left,field.Width-1);
                Expect(field.Value==Keys.None,"The clear icon removes a mouse assignment without arming the field");
                MouseDown(field,MouseButtons.Left);
                typeof(KeyField).GetMethod("OnLostFocus",Private).Invoke(field,new object[]{EventArgs.Empty});
                MouseDown(field,MouseButtons.Middle);
                Expect(field.Value==Keys.None,"Losing focus cancels mouse capture");
            }
            using(var d=new SequenceDialog(1,Keys.None,new List<SequenceStep>())){
                var sequenceStyle=(CreateParams)typeof(SequenceDialog).GetProperty("CreateParams",Private).GetValue(d,null);
                const int appWindow=0x40000,toolWindow=0x80,noActivate=0x08000000;
                Expect(d.ShowInTaskbar && (sequenceStyle.ExStyle&(appWindow|toolWindow|noActivate))==appWindow,
                    "The modal sequence editor requests its own Alt+Tab entry");
                var fields=Get<Panel>(d,"rows").Controls.OfType<KeyField>().OrderBy(c=>c.Top).ToArray();
                var trigger=Get<KeyField>(d,"trigger");
                MouseDown(trigger,MouseButtons.Left);
                MouseDown(trigger,MouseButtons.Middle);
                MouseDown(fields[0],MouseButtons.Left);
                MouseDown(fields[0],MouseButtons.XButton1);
                MouseDown(fields[1],MouseButtons.Left);
                MouseDown(fields[1],MouseButtons.XButton2);
                var sequence=d.ReadSequence();
                Expect(sequence.Trigger==Keys.MButton && sequence.Steps.Select(s=>s.Key).SequenceEqual(new[]{Keys.XButton1,Keys.XButton2}),
                    "The sequence editor accepts a middle button trigger and both side buttons as steps");
            }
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
                    var profile=TestProfiles.WithRules();
                    profile.Stops.Add(Keys.Menu);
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
                    RejectDuplicate(rules[0].Key,Keys.W,note,"Action rejects a pause");
                    RejectDuplicate(rules[1].Key,Keys.D1,note,"Action rejects another action");
                    RejectDuplicate(triggers[0],Keys.F10,note,"Sequence trigger rejects an additional start");
                    RejectDuplicate(triggers[0],Keys.F2,note,"Sequence trigger rejects a stop");
                    RejectDuplicate(start,Keys.A,note,"Primary start rejects a sequence step");
                    RejectDuplicate(extra[1],Keys.F5,note,"Additional start rejects a sequence trigger");
                    RejectDuplicate(stops[0],Keys.F6,note,"Stop rejects a sequence trigger");
                    RejectDuplicate(stops[1],Keys.B,note,"Stop rejects a sequence step");
                    Expect(!Get<bool>(m,"dirty"),"Rejected assignments leave the saved profile unmodified");

                    var first=m.ReadEditor().Sequences[0];
                    var find=typeof(MainForm).GetMethod("KeyConflict",Private);
                    using(var d=new SequenceDialog(1,first.Trigger,first.Steps,
                        key=>(string)find.Invoke(m,new object[]{key,triggers[0]}))){
                        var trigger=Get<KeyField>(d,"trigger");
                        var message=Get<Label>(d,"message");
                        d.AddLine(Keys.None,75);
                        var steps=Get<Panel>(d,"rows").Controls.OfType<KeyField>().OrderBy(c=>c.Top).ToArray();
                        RejectDuplicate(trigger,Keys.F1,message,"Dialog trigger rejects the primary start");
                        RejectDuplicate(trigger,Keys.LMenu,message,"Dialog trigger rejects a sided variant of a generic stop");
                        RejectDuplicate(steps[2],Keys.F11,message,"Added step rejects an additional start");
                        RejectDuplicate(steps[2],Keys.F2,message,"Added step rejects a stop");
                        foreach(var key in new[]{Keys.A,Keys.C,Keys.D4,Keys.F6,Keys.W}){
                            Assign(trigger,key);
                            Assign(steps[2],key);
                            var result=d.ReadSequence();
                            Expect(result.Trigger==key && result.Steps.Last().Key==key,
                                "Dialog trigger and step can share "+key+" with each other and existing assignments");
                        }
                        Assign(trigger,Keys.F5);
                        Assign(steps[2],Keys.A);
                        var sequence=d.ReadSequence();
                        Expect(sequence.Trigger==Keys.F5 && sequence.Steps.Select(s=>s.Key).SequenceEqual(new[]{Keys.A,Keys.B,Keys.A})
                            && sequence.Steps.Last().WaitMs==75,"A-B-A repeated output steps accepted with their own waits");
                    }
                    Assign(rules[0].Key,Keys.F5);
                    Assign(rules[1].Key,Keys.A);
                    Expect(rules[0].Key.Value==Keys.F5 && rules[1].Key.Value==Keys.A,
                        "Regular actions may reuse an existing trigger and step");
                    Assign(pauses[2],Keys.F6);
                    Assign(pauses[3],Keys.C);
                    Expect(pauses[2].Value==Keys.F6 && pauses[3].Value==Keys.C,
                        "Pauses may reuse an existing trigger and step");
                    RejectDuplicate(pauses[4],Keys.F6,note,"A shared trigger still blocks a second pause");
                    RejectDuplicate(rules[0].Key,Keys.C,note,"A step shared with a pause still blocks a regular action");
                    foreach(var key in new[]{Keys.X,Keys.D4,Keys.C,Keys.F6}){
                        Assign(triggers[0],key);
                        Expect(triggers[0].Value==key,"Main form trigger can share "+key+" with existing assignments");
                    }
                    pauses[4].Value=Keys.ControlKey;
                    Assign(triggers[0],Keys.LControlKey);
                    RejectDuplicate(stops[0],Keys.RControlKey,note,"A generic pause still blocks a sided stop");
                    m.WriteFile(file);
                    m.Display(Profile.Read(file),file);
                    var shared=m.ReadEditor();
                    Expect(shared.Pauses.SequenceEqual(new[]{Keys.X,Keys.W,Keys.F6,Keys.C,Keys.ControlKey}) &&
                        shared.Sequences[0].Trigger==Keys.LControlKey && shared.Sequences[1].Trigger==Keys.F6 &&
                        shared.Sequences[1].Steps.Single().Key==Keys.C && !Get<bool>(m,"dirty"),
                        "Shared triggers, steps and generic pause modifiers survive editor save and reload");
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
        static void TestRevertedEdits()
        {
            string file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Edits-"+Guid.NewGuid().ToString("N")+".ini");
            try{
                using(var m=new MainForm()){
                    Get<Timer>(m,"timer").Stop();
                    var random=Get<CheckBox>(m,"random");
                    var modified=Get<Label>(m,"modified");
                    random.Checked=false;
                    random.Checked=true;
                    Expect(!Get<bool>(m,"dirty") && modified.Text=="","Restoring a new profile clears the unsaved marker");

                    var profile=TestProfiles.WithRules();
                    profile.Sequences.Add(new KeySequence{Slot=2,Trigger=Keys.F5,Steps={new SequenceStep{Key=Keys.A,WaitMs=100}}});
                    profile.Save(file);
                    m.Display(Profile.Read(file),file);
                    var interval=Get<RuleRow[]>(m,"rules")[0].Interval;
                    Expect(!Get<bool>(m,"dirty") && interval.Milliseconds==500,"Opening a profile establishes a clean baseline");
                    interval.Milliseconds=600;
                    random.Checked=false;
                    interval.Milliseconds=500;
                    Expect(Get<bool>(m,"dirty") && modified.Text!="","Restoring one of two edits leaves the other unsaved");
                    random.Checked=true;
                    Expect(!Get<bool>(m,"dirty") && modified.Text=="","Restoring both edits clears the unsaved marker");
                    interval.Text="";
                    Expect(!Get<bool>(m,"valid") && Get<bool>(m,"dirty"),"An invalid edit still needs a discard decision");
                    interval.Text="0500";
                    Expect(Get<bool>(m,"valid") && !Get<bool>(m,"dirty"),"Restoring the same numeric interval clears the invalid edit");

                    var mode=Get<Choice[]>(m,"modes")[1];
                    var steps=Get<List<SequenceStep>[]>(m,"steps")[1];
                    mode.SelectedIndex=1;
                    Expect(Get<bool>(m,"dirty"),"Changing a sequence mode marks the profile unsaved");
                    steps[0].WaitMs=200;
                    mode.SelectedIndex=0;
                    Expect(Get<bool>(m,"dirty"),"Restoring a sequence mode cannot hide an edited step");
                    var apply=typeof(MainForm).GetMethod("ApplySequence",Private);
                    var original=new KeySequence{Trigger=Keys.F5,Steps={new SequenceStep{Key=Keys.A,WaitMs=100}}};
                    apply.Invoke(m,new object[]{1,original});
                    Expect(!Get<bool>(m,"dirty"),"Equivalent replacement steps restore the original sequence");
                    apply.Invoke(m,new object[]{1,null});
                    Expect(Get<bool>(m,"dirty") && Get<bool>(m,"valid"),"Clearing a sequence is a complete edit");
                    apply.Invoke(m,new object[]{1,original});
                    Expect(!Get<bool>(m,"dirty") && (bool)typeof(MainForm).GetMethod("DiscardOrSave",Private).Invoke(m,null),
                        "Restoring a deleted sequence skips the save prompt");

                    interval.Milliseconds=700;
                    try{
                        m.WriteFile(Path.Combine(Path.GetDirectoryName(file),"INPUT.ini"));
                        throw new Exception("The protected filename was accepted");
                    }catch(InvalidDataException){}
                    Expect(Get<bool>(m,"dirty"),"A failed save keeps the edited value unsaved");
                    interval.Milliseconds=500;
                    Expect(!Get<bool>(m,"dirty"),"A failed save leaves the old comparison value intact");
                    interval.Milliseconds=700;
                    m.WriteFile(file);
                    Expect(!Get<bool>(m,"dirty"),"Saving clears pending edits");
                    interval.Milliseconds=500;
                    Expect(Get<bool>(m,"dirty"),"The old interval differs from the last saved value");
                    interval.Milliseconds=700;
                    Expect(!Get<bool>(m,"dirty") && modified.Text=="","Restoring the last saved interval clears the unsaved marker");
                }
            }finally{if(File.Exists(file))File.Delete(file);}
        }
        static void PaintCheck(CheckBox check,Bitmap image,bool fresh)
        {
            using(var graphics=Graphics.FromImage(image))
            using(var paint=new PaintEventArgs(graphics,check.ClientRectangle)){
                if(fresh)graphics.Clear(check.BackColor);
                check.GetType().GetMethod("OnPaint",Private).Invoke(check,new object[]{paint});
            }
        }
        static bool SamePixels(Bitmap a,Bitmap b)
        {
            for(int y=0;y<a.Height;y++)
                for(int x=0;x<a.Width;x++)
                    if(a.GetPixel(x,y)!=b.GetPixel(x,y))return false;
            return true;
        }
        static bool CenteredOption(CheckBox check)
        {
            using(var image=new Bitmap(check.Width,check.Height)){
                PaintCheck(check,image,true);
                int split;
                using(var graphics=Graphics.FromImage(image))
                    split=CheckBoxRenderer.GetGlyphSize(graphics,
                        System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedNormal).Width+2;
                int[] top={check.Height,check.Height},bottom={-1,-1};
                for(int y=0;y<image.Height;y++)
                    for(int x=0;x<image.Width;x++){
                        if(image.GetPixel(x,y).ToArgb()==check.BackColor.ToArgb())continue;
                        int i=x<split ? 0 : 1;
                        top[i]=Math.Min(top[i],y);
                        bottom[i]=Math.Max(bottom[i],y);
                    }
                return bottom[0]>=0 && bottom[1]>=0 &&
                    Math.Abs(top[0]+bottom[0]-top[1]-bottom[1])<=4;
            }
        }
        static void TestOptionRepaint()
        {
            using(var receiver=new ReceiverForm())
            using(var m=new MainForm()){
                Get<Timer>(m,"timer").Stop();
                m.Display(TestProfiles.WithRules(),null);
                Bind(m,receiver);
                var style=Get<Choice>(m,"style");
                var check=Get<CheckBox>(m,"random");
                var minimize=Get<CheckBox>(m,"autoPark");
                style.SelectedIndex=(int)AppStyle.Dark;
                using(var reused=new Bitmap(check.Width,check.Height))
                using(var clean=new Bitmap(check.Width,check.Height)){
                    // An already displayed checkbox can be repainted over its last frame.
                    // A clean DrawToBitmap alone misses text left behind on a state change.
                    PaintCheck(check,reused,true);
                    Expect(CenteredOption(check) && CenteredOption(minimize),
                        "Idle random and auto-minimize labels align with their checkboxes");
                    Sample(m,0,true);Sample(m,10,true,Keys.F1);
                    foreach(var mode in new[]{AppStyle.Dark,AppStyle.Light,AppStyle.System,AppStyle.Dark}){
                        style.SelectedIndex=(int)mode;
                        PaintCheck(check,reused,false);
                        PaintCheck(check,clean,true);
                        Expect(!check.Enabled && SamePixels(reused,clean) && CenteredOption(check) && CenteredOption(minimize),
                            "Running options stay aligned without old text in "+mode);
                    }
                    Sample(m,20,true,Keys.F2);
                    PaintCheck(check,reused,false);
                    PaintCheck(check,clean,true);
                    Expect(check.Enabled && SamePixels(reused,clean),"Stopping clears the disabled random-mode label");
                    minimize.Enabled=false;
                    Expect(CenteredOption(minimize),"Disabled auto-minimize text stays aligned");
                }
                style.SelectedIndex=(int)AppStyle.System;
            }
        }
        static void TestStyles()
        {
            using(var m=new MainForm())
            using(var receiver=new ReceiverForm())
            using(var dialog=new SequenceDialog(1,Keys.F5,new List<SequenceStep>())){
                Get<Timer>(m,"timer").Stop();
                var style=Get<Choice>(m,"style");
                Expect(style.Items.Cast<string>().SequenceEqual(new[]{"시스템","라이트","다크"}) &&
                    style.SelectedIndex==(int)AppStyle.System && Surface.Dark==Surface.SystemDark(),
                    "Style defaults to the Windows app setting");
                m.AddOwnedForm(receiver);
                m.AddOwnedForm(dialog);
                var profile=TestProfiles.WithRules();
                var file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"style.ini");
                m.Display(profile,file);
                var rows=Get<RuleRow[]>(m,"rules");
                var step=Get<Panel>(dialog,"rows").Controls.OfType<TimeField>().First();
                foreach(var mode in new[]{AppStyle.Light,AppStyle.Dark}){
                    style.SelectedIndex=(int)mode;
                    Draw(m,"style-test-"+mode);
                    bool dark=mode==AppStyle.Dark;
                    Expect(Surface.Dark==dark && (m.BackColor.GetBrightness()<m.ForeColor.GetBrightness())==dark &&
                        receiver.BackColor==m.BackColor && dialog.BackColor==m.BackColor &&
                        Get<Label>(receiver,"held").ForeColor==Surface.Accent.Value &&
                        Get<Label>(dialog,"message").ForeColor==Surface.Muted.Value,
                        mode+" repaints the editor and both open helper windows");
                    var key=rows[0].Key;
                    using(var bitmap=new Bitmap(key.Width,key.Height)){
                        key.DrawToBitmap(bitmap,new Rectangle(Point.Empty,key.Size));
                        Expect(bitmap.GetPixel(2,2).ToArgb()==Surface.Edge.Value.ToArgb() &&
                            rows[0].Interval.BackColor==Surface.Edge.Value && rows[3].Interval.ReadOnly &&
                            rows[3].Interval.BackColor==Surface.Inactive.Value && step.BackColor==Surface.Edge.Value &&
                            style.BackColor==Surface.Input.Value && style.ForeColor==Surface.Ink.Value,
                            mode+" updates custom keys, choices and editable and read-only timing fields");
                    }
                    m.SetStylePreference(mode,delegate{throw new Exception("Explicit styles must ignore Windows changes");});
                }
                Expect(Get<Profile>(m,"profile")==profile && Get<string>(m,"path")==file && !Get<bool>(m,"dirty"),
                    "Style selection leaves the loaded profile and its saved state untouched");
                style.SelectedIndex=(int)AppStyle.System;
                m.SetStylePreference(AppStyle.System,()=>false);
                var light=receiver.BackColor;
                m.SetStylePreference(AppStyle.System,()=>true);
                Expect(Surface.Dark && receiver.BackColor!=light && dialog.BackColor==m.BackColor,
                    "System mode follows live Windows app color changes in owned forms");
                rows[0].Interval.Text="750";
                Bind(m,receiver);
                Sample(m,0,true);Sample(m,10,true,Keys.F1);
                var engine=Get<Engine>(m,"engine");
                style.SelectedIndex=(int)AppStyle.Light;
                Sample(m,180,true);
                Expect(style.Enabled && !Get<Button>(m,"recent").Enabled && !Surface.Dark && engine.Running && engine==Get<Engine>(m,"engine") &&
                    engine.FourHeld && engine.FourCount==1 && Held(receiver)=="4" && Get<bool>(m,"dirty") &&
                    rows[0].Interval.Text=="750","Changing style during a run keeps held keys and unsaved edits");
                Sample(m,200,true,Keys.F2);
                style.SelectedIndex=(int)AppStyle.System;
                Expect(!engine.Running && Get<Button>(m,"recent").Enabled && Held(receiver)=="—" && Surface.Dark==Surface.SystemDark(),
                    "Stop still releases input and returning to System reads the current Windows setting");
            }
        }
        static void TestManualReturn()
        {
            using(var receiver=new ReceiverForm())
            using(var m=new MainForm()){
                Get<Timer>(m,"timer").Stop();
                m.Display(TestProfiles.WithRules(),null);
                Bind(m,receiver);
                Sample(m,0,true);Sample(m,20,true,Keys.F1);Sample(m,40,true,Keys.T);
                Expect(Get<Keys>(m,"returnKey")==Keys.T && !Get<Engine>(m,"engine").Running && Held(receiver)=="—",
                    "A configured stop takes priority over the default return key");
            }
            foreach(var key in new[]{Keys.T,Keys.F8,Keys.XButton2,Keys.None})
            using(var receiver=new ReceiverForm())
            using(var m=new MainForm()){
                Get<Timer>(m,"timer").Stop();
                typeof(MainForm).GetField("returnKey",Private).SetValue(m,key);
                var p=TestProfiles.WithRules();
                p.Stops.Remove(Keys.T);
                p.MinPress=p.MaxPress=80;
                p.Rules.Single(r=>r.Key==Keys.D4).Pause=false;
                var sequence=new KeySequence{Slot=1,Trigger=Keys.F5,Steps={
                    new SequenceStep{Key=Keys.A,WaitMs=100},new SequenceStep{Key=Keys.B,WaitMs=200}}};
                p.Sequences.Add(sequence);
                m.Display(p,null);
                Bind(m,receiver);
                Sample(m,0,true);Sample(m,20,true,Keys.F1,Keys.F5);
                var engine=Get<Engine>(m,"engine");
                if(key==Keys.None){
                    Sample(m,40,true,Keys.T);
                    Expect(engine.FourHeld && engine.Progress(sequence,40).Value.Down,
                        "Turning return off removes protection for T");
                    continue;
                }
                Sample(m,40,false,key);
                Sample(m,50,true,key);Sample(m,55,true,key);
                Sample(m,60,true);
                Expect(engine.FourHeld && engine.Progress(sequence,60).Value.Down,
                    "Background presses and a key held across focus return are ignored for "+key);

                const long pressed=70;
                long until=pressed+MainForm.ReturnTimeoutMs;
                int hits=Get<int>(receiver,"hits");
                Sample(m,pressed,true,key);
                Expect(engine.Running && !engine.FourHeld && Held(receiver)=="—" &&
                    engine.Progress(sequence,pressed).Value.Paused,"Manual return releases exempt holds and sequences for "+key);
                Sample(m,pressed+500,true,key);Sample(m,pressed+700,true);Sample(m,until-1,true);
                Expect(engine.Count==hits && Get<int>(receiver,"hits")==hits && Held(receiver)=="—" &&
                    engine.Progress(sequence,until-1).Value.RemainingMs==100,
                    "No skills or duplicate return are sent during protection for "+key);
                Sample(m,until,true);
                Expect(engine.FourHeld && engine.FourCount==2 && !engine.Progress(sequence,until).Value.Paused,
                    "A missing town transition times out without rearming a held return key for "+key);
                Sample(m,until+99,true);
                Expect(engine.PressCount(Keys.B)==0,"The sequence preserves its remaining wait for "+key);
                Sample(m,until+100,true);
                Expect(engine.PressCount(Keys.B)==1 && engine.PressCount(key)==0 && Get<int>(receiver,"hits")==engine.Count,
                    "The next sequence step resumes without replaying "+key);
                Sample(m,until+110,true,key);Sample(m,until+120,true,Keys.F2);
                Expect(!engine.Running && Held(receiver)=="—","Stop works during a second manual return for "+key);
                Sample(m,until+130,true);Sample(m,until+150,true,Keys.F1);
                Expect(Get<Engine>(m,"engine").FourHeld,"Restart does not inherit the previous return guard for "+key);
            }
        }
        static void RunTests()
        {
            using(var m=new MainForm())
            using(var receiver=new ReceiverForm())
            {
                Get<Timer>(m,"timer").Stop();
                var rows=Get<RuleRow[]>(m,"rules");
                var initial=m.ReadEditor();
                Expect(m.Text=="새 파일" && Get<string>(m,"path")==null && !Get<bool>(m,"dirty"),
                    "An editor without a session opens an unmodified new file");
                Expect(initial.StartKeys.SequenceEqual(new[]{Keys.F1}) && initial.Stops.SequenceEqual(new[]{Keys.F2}) &&
                    initial.Pauses.Count==0 && initial.RandomEnabled,"New file has only F1 and F2 assigned and random mode enabled");
                Expect(rows.Length==9 && rows.All(r=>r.Key.Value==Keys.None) && initial.Rules.Count==0 &&
                    initial.DisabledRules.Count==0 && initial.Sequences.Count==0,"New file has no actions or sequences");
                Expect(!Get<Button>(m,"run").Enabled,"Cannot run without binding");
                // Render the shipped example when available without touching the user's session.
                string example=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","ini","연속키예제.ini"));
                if(File.Exists(example)){
                    var loaded=Profile.Read(example);
                    m.Display(loaded,example);
                    var mixed=loaded.Sequences.Single(s=>s.Trigger==Keys.F5);
                    using(var dialog=new SequenceDialog(mixed.Slot,mixed.Trigger,mixed.Steps)){
                        var keys=dialog.ReadSequence().Steps;
                        Expect(keys[2].Key==Keys.MButton && keys[7].Key==Keys.RButton,
                            "The F5 editor shows MMB and RMB in the bundled example");
                        Draw(dialog,"sequence-mouse");
                    }
                    var sequence=loaded.Sequences.Single(s=>s.Trigger==Keys.F7);
                    using(var dialog=new SequenceDialog(sequence.Slot,sequence.Trigger,sequence.Steps)){
                        Draw(dialog,"sequence-long");
                        var panel=Get<Panel>(dialog,"rows");
                        var last=panel.Controls.OfType<KeyField>().Last();
                        panel.ScrollControlIntoView(last);
                        Expect(dialog.ReadSequence().Steps.Count==32 && !Get<Button>(dialog,"add").Enabled &&
                            panel.AutoScroll && last.Bottom<=panel.ClientSize.Height && last.Top>=0,
                            "All 32 example steps fit the editor by scrolling to the last key");
                        Draw(dialog,"sequence-end");
                    }
                }
                Draw(m,"initial");
                var style=Get<Choice>(m,"style");
                foreach(var mode in new[]{AppStyle.Light,AppStyle.Dark}){
                    style.SelectedIndex=(int)mode;
                    Draw(m,"style-"+mode);
                }
                style.SelectedIndex=(int)AppStyle.System;
                m.Display(TestProfiles.WithRules(),null);
                Expect(rows[3].Key.Value==Keys.D4 && rows[3].Type.SelectedItem.ToString()=="누르고있기","Test profile displays D4 hold");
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
                Sample(m,299,true);
                Expect(Held(receiver)=="—","No repeat or hold during the keyboard pause delay");
                Sample(m,300,true);
                Sample(m,410,true);
                Expect(Held(receiver)=="4" && engine.FourCount==2,"Resume D4");
                Sample(m,420,false,Keys.F2);
                Expect(engine.Running && Held(receiver)=="4","F2 in another app leaves the run and held key intact");
                Sample(m,425,true,Keys.F2);Sample(m,430,true,Keys.F2);
                Expect(engine.Running && Held(receiver)=="4","F2 held across focus return cannot stop the run");
                Sample(m,435,true);Sample(m,440,true,Keys.F2);
                Expect(!engine.Running && Held(receiver)=="—","A fresh F2 press in the target releases all keys");
                Sample(m,450,true);Sample(m,465,true,Keys.F1);Sample(m,480,true,Keys.T);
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

                // BackgroundTriggers was only available in v1. Exercise it in a genuine old file.
                File.WriteAllText(file,"[SETTING]\r\nWindow=디아블로 IV\r\nKeyStart=VK_F1\r\nKeyStop01=VK_F2\r\n"+
                    "[KeyWindow]\r\nFormatVersion=1\r\nBackgroundTriggers=1\r\nTrigger1=VK_F5\r\nSteps1=A:100\r\n",
                    System.Text.Encoding.Unicode);
                try { m.Display(Profile.Read(file),file); }
                finally { File.Delete(file); }
                Bind(m,receiver);
                Sample(m,1050,false);Sample(m,1070,false,Keys.F5);
                Expect(Get<Engine>(m,"engine")==null && Held(receiver)=="—","A v1 opt-in cannot start a sequence outside the target");
            }
        }
        [STAThread] public static int Main()
        {
            try{
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                RunTests();
                TestManualReturn();
                TestKeyboardCapture();
                TestMouseFields();
                TestExtraStartsAndDuplicates();
                TestRevertedEdits();
                TestStyles();
                TestOptionRepaint();
                return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}
