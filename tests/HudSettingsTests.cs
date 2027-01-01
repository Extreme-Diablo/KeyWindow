using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace KeyWindow
{
    internal static class HudSettingsTests
    {
        const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        static T Get<T>(object obj,string name)
        {
            return (T)obj.GetType().GetField(name,Private).GetValue(obj);
        }
        static void Check(bool value,string label)
        {
            if(!value)throw new Exception(label);
            Console.WriteLine("PASS "+label);
        }
        static void Click(IButtonControl button)
        {
            typeof(Button).GetMethod("OnClick",Private).Invoke(button,new object[]{EventArgs.Empty});
        }
        static void Draw(Form dialog,string file)
        {
            typeof(Control).GetMethod("CreateControl",Private,null,new[]{typeof(bool)},null)
                .Invoke(dialog,new object[]{true});
            dialog.PerformLayout();
            using(var bitmap=new Bitmap(dialog.Width,dialog.Height)){
                dialog.DrawToBitmap(bitmap,new Rectangle(Point.Empty,dialog.Size));
                bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,file));
            }
        }
        static void Options()
        {
            var original=new HudSettings();
            Check(original.Serialize()=="1,300,3,111111111" && !original.ShowOsd,
                "Screen recognition and return checks default on, OSD defaults off");
            using(var dialog=new HudSettingsDialog(original,()=>null)){
                var test=dialog.Controls.OfType<ActionControl>().Single(b=>b.Text=="인식 테스트");
                var enable=Get<OptionCheck>(dialog,"enabled");
                var ms=Get<TimeField>(dialog,"interval");
                var count=Get<TimeField>(dialog,"confirmations");
                var save=(Button)dialog.AcceptButton;
                Draw(dialog,"hud-settings.png");
                Check(!dialog.Visible && test.Enabled && enable.Checked && ms.Text=="300" && count.Text=="3",
                    "One live test entry point is available with default timing");
                ms.Text="99";
                Check(!save.Enabled,"A too-short interval blocks saving");
                ms.Text="1000";
                count.Text="6";
                Check(!save.Enabled,"A too-large confirmation count blocks saving");
                enable.Checked=false;
                Check(save.Enabled && test.Enabled && !ms.Enabled && !Get<OptionCheck>(dialog,"verify").Enabled,
                    "Disabling automatic capture keeps the explicit test available");
                enable.Checked=true;
                ms.Text="500";
                count.Text="2";
                Get<OptionCheck>(dialog,"inventory").Checked=false;
                Get<OptionCheck>(dialog,"resume").Checked=false;
                Get<OptionCheck>(dialog,"verify").Checked=false;
                Click(save);
                Check(dialog.DialogResult==DialogResult.OK && dialog.Settings.Serialize()=="1,500,2,111101010" &&
                    original.PauseInventory && original.VerifyReturn && original.AutoResume,"Save applies an independent settings snapshot");
            }
            using(var dialog=new HudSettingsDialog(original,()=>null)){
                Get<OptionCheck>(dialog,"showOsd").Checked=true;
                Get<OptionCheck>(dialog,"enabled").Checked=false;
                Click(dialog.CancelButton);
                Check(dialog.DialogResult==DialogResult.Cancel && dialog.Settings.Enabled && !dialog.Settings.ShowOsd,
                    "Cancel discards pending recognition and OSD edits");
            }
            HudSettings withOsd;
            using(var dialog=new HudSettingsDialog(original,()=>null)){
                var osd=Get<OptionCheck>(dialog,"showOsd");
                var enable=Get<OptionCheck>(dialog,"enabled");
                Check(osd.Enabled && !osd.Checked && osd.Text=="OSD 표시","OSD is an explicit opt-in");
                osd.Checked=true;
                enable.Checked=false;
                Check(!osd.Enabled && osd.Checked,"The master switch disables OSD without erasing the selection");
                Click(dialog.AcceptButton);
                withOsd=dialog.Settings;
                Check(!withOsd.Enabled && withOsd.ShowOsd && !original.ShowOsd,
                    "Save preserves a dormant OSD preference independently of the original settings");
            }
            using(var dialog=new HudSettingsDialog(withOsd,()=>null)){
                var osd=Get<OptionCheck>(dialog,"showOsd");
                Check(!osd.Enabled && osd.Checked,"Reopening restores the dormant OSD preference");
                Get<OptionCheck>(dialog,"enabled").Checked=true;
                Check(osd.Enabled && osd.Checked,"Turning recognition back on restores OSD");
                Click(dialog.AcceptButton);
                withOsd=dialog.Settings;
                Check(withOsd.Enabled && withOsd.ShowOsd,"Save enables OSD for an active game");
            }
            using(var dialog=new HudSettingsDialog(withOsd,()=>null)){
                Get<OptionCheck>(dialog,"showOsd").Checked=false;
                Click(dialog.AcceptButton);
                Check(dialog.Settings.Serialize()==original.Serialize() && withOsd.ShowOsd,
                    "Clearing OSD returns to the original nine-flag format");
            }
            using(var f=new MainForm()){
                Get<Timer>(f,"timer").Stop();
                Draw(f,"hud-main.png");
                typeof(MainForm).GetMethod("BuildTrayMenu",Private).Invoke(f,null);
                typeof(MainForm).GetMethod("RefreshTrayMenu",Private).Invoke(f,new object[]{0L});
                Check(Get<Button>(f,"hudButton").Enabled && Get<ToolStripMenuItem>(f,"hudItem").Enabled,
                    "Settings are available from both the main form and the tray when unbound");
            }
        }
        static void EditWhileRunning()
        {
            using(var receiver=new ReceiverForm())
            using(var f=new MainForm()){
                Get<Timer>(f,"timer").Stop();
                var profile=TestProfiles.WithRules();
                profile.MinPress=profile.MaxPress=20;
                var seq=new KeySequence{Trigger=Keys.F5,Slot=1,Steps={
                    new SequenceStep{Key=Keys.A,WaitMs=100},new SequenceStep{Key=Keys.B,WaitMs=100}}};
                profile.Sequences.Add(seq);
                f.Display(profile,null);
                typeof(MainForm).GetField("target",Private).SetValue(f,Target.ForTest(receiver.Handle));
                var front=Target.GetForegroundWindow();
                f.SampleControls(true,k=>false,0);
                f.SampleControls(true,k=>k==Keys.F1,20);
                var engine=Get<Engine>(f,"engine");
                var button=Get<Button>(f,"hudButton");
                var run=Get<Button>(f,"run");
                Check(engine.FourHeld && button.Enabled,"The main screen settings button stays enabled during input");
                Click(button);
                var dialog=Get<HudSettingsDialog>(f,"hudEditor");
                Check(dialog.Visible && !dialog.Modal && f.Enabled && run.Enabled && !dialog.ContainsFocus &&
                    Target.GetForegroundWindow()==front,"Opening screen settings leaves the main window and stop button usable");
                Get<TimeField>(dialog,"interval").Text="500";
                // The demo receiver always follows the disconnected preview path, without opening WGC.
                dialog.Controls.OfType<ActionControl>().Single(b=>b.Text=="인식 테스트").PerformClick();
                var preview=Get<Form>(Get<HudPreview>(dialog,"preview"),"regions");
                int count=engine.Count;
                f.SampleControls(true,k=>false,40);
                f.SampleControls(true,k=>false,700);
                Check(preview.Visible && !preview.ContainsFocus && Target.GetForegroundWindow()==front &&
                    dialog.PreviewStatus=="연결된 게임 창이 없습니다." && f.hudSettings.IntervalMs==300 &&
                    engine.Count>count && engine.FourHeld && engine.FourCount==1,
                    "The preview neither interrupts running input nor applies pending edits");
                f.SampleControls(true,k=>k==Keys.F2,740);
                Check(!engine.Running && !engine.FourHeld && dialog.Visible && preview.Visible && run.Enabled,
                    "F2 stops input without dismissing the settings or preview");
                Click(run);
                engine=Get<Engine>(f,"engine");
                Check(engine.Running && engine.FourHeld && dialog.Visible && preview.Visible,
                    "The main start button works without closing either window");
                Click(run);
                Check(!engine.Running && !engine.FourHeld && preview.Visible,
                    "The main stop button leaves the preview open");
                f.SampleControls(true,k=>false,760);
                f.SampleControls(true,k=>k==Keys.F5,780);
                engine=Get<Engine>(f,"engine");
                Check(engine.SequenceOnly && engine.IsSequenceRunning(seq) && engine.PressCount(Keys.A)==1,
                    "A standalone sequence can start while the preview is open");
                f.SampleControls(true,k=>false,800);
                f.SampleControls(true,k=>k==Keys.F1,820);
                Check(engine.FourHeld && engine.IsSequenceRunning(seq) && preview.Visible && f.hudSettings.IntervalMs==300,
                    "F1 restarts ordinary input alongside the sequence using only confirmed settings");
                dialog.CancelButton.PerformClick();
                Check(dialog.IsDisposed && preview.IsDisposed && Get<HudSettingsDialog>(f,"hudEditor")==null &&
                    f.hudSettings.IntervalMs==300 && engine==Get<Engine>(f,"engine") && engine.FourHeld &&
                    engine.IsSequenceRunning(seq),"Cancel closes both windows and keeps the original run and settings");
                f.SampleControls(true,k=>false,840);
                Click(button);
                dialog=Get<HudSettingsDialog>(f,"hudEditor");
                Get<TimeField>(dialog,"interval").Text="500";
                dialog.AcceptButton.PerformClick();
                f.SampleControls(true,k=>false,900);
                Check(dialog.IsDisposed && Get<HudSettingsDialog>(f,"hudEditor")==null && f.hudSettings.IntervalMs==500 &&
                    engine==Get<Engine>(f,"engine") && engine.FourHeld && engine.FourCount==1 &&
                    engine.PressCount(Keys.B)==1 && Get<long?>(f,"startedAt")==780 && Target.GetForegroundWindow()==front,
                    "Confirm changes settings without restarting holds, sequence timing or the run clock");
                Click(run);
            }
        }
        static void State()
        {
            string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,Guid.NewGuid().ToString("N")+".state");
            try{
                var session=new WindowSession();
                session.Save(path);
                var defaults=WindowSession.Read(path).Hud;
                Check(File.ReadAllLines(path).Length==4 && defaults.Enabled && !defaults.ShowOsd,
                    "A legacy state file uses default recognition and requires no migration");
                session.Hud.ShowOsd=true;
                session.Save(path);
                Check(File.ReadAllLines(path).Last()=="Hud=2,300,3,1111111111" && WindowSession.Read(path).Hud.ShowOsd,
                    "OSD alone persists in the optional version 2 state line");
                session.Hud.ShowOsd=false;
                session.Save(path);
                Check(File.ReadAllLines(path).Length==4 && !WindowSession.Read(path).Hud.ShowOsd,
                    "Clearing OSD alone restores the minimal legacy state");
                session.Hud=HudSettings.Parse("1,1000,5,010101010");
                session.Save(path);
                var saved=WindowSession.Read(path).Hud;
                Check(saved.Serialize()=="1,1000,5,010101010" && !saved.Enabled && saved.PauseTown &&
                    !saved.PauseMounted && saved.PauseMissing && !saved.PauseInventory && saved.PauseMenu &&
                    !saved.AutoResume && saved.StopOnDeath && !saved.VerifyReturn && !saved.ShowOsd,
                    "Version 1 settings retain every option and leave OSD off");
                session.Hud.ShowOsd=true;
                session.Save(path);
                saved=WindowSession.Read(path).Hud;
                Check(saved.Serialize()=="2,1000,5,0101010101" && saved.ShowOsd && !saved.Enabled &&
                    HudSettings.Parse("2,1000,5,0101010100").Serialize()=="1,1000,5,010101010",
                    "OSD round-trips with custom options and a disabled master switch");
                File.AppendAllText(path,"Hud="+saved.Serialize()+Environment.NewLine);
                try{WindowSession.Read(path);throw new Exception("Duplicate Hud accepted");}
                catch(InvalidDataException){}
                foreach(string invalid in new[]{"","1,99,1,111111111","1,1001,1,111111111","1,100,0,111111111",
                    "1,100,6,111111111","1,100,1,111111112","2,100,1,111111111","1,100,1,11111111",
                    "1,100,1,1111111111","2,100,1,1111111112","2,100,1,11111111111","3,100,1,1111111111"}){
                    try{HudSettings.Parse(invalid);throw new Exception("Invalid Hud accepted "+invalid);}
                    catch(InvalidDataException){}
                }
                Check(true,"Duplicate, malformed and out-of-range settings are rejected");
            }finally{if(File.Exists(path))File.Delete(path);}
        }
        static void Preview()
        {
            // Exercise the presentation path without showing a window or requesting WGC access.
            Type window=typeof(HudPreview).GetNestedType("Regions",BindingFlags.NonPublic);
            Type frame=typeof(HudPreview).GetNestedType("Sample",BindingFlags.NonPublic);
            using(var parent=new HudSettingsDialog(new HudSettings(),()=>null))
            using(var view=(Form)Activator.CreateInstance(window,Private,null,new object[]{parent},null))
            using(var blank=new Bitmap(1280,720)){
                var overlay=(CheckBox)view.Controls["HudRegions"];
                var detail=view.Controls["HudDetail"];
                var result=view.Controls["HudResult"];
                var clear=window.GetMethod("Clear",Private);
                var update=window.GetMethod("UpdateFrame",Private);
                clear.Invoke(view,new object[]{"연결된 게임 창이 없습니다."});
                Draw(view,"hud-preview.png");
                Check(!view.Visible && overlay.Checked && !overlay.Enabled && detail.Text.Contains("예시") &&
                    !result.Text.Contains("인식 결과"),"Disconnected preview labels both examples without a live verdict");
                var detector=new HudDetector();
                var scenes=new HudScene();
                var data=blank.LockBits(new Rectangle(Point.Empty,blank.Size),System.Drawing.Imaging.ImageLockMode.ReadOnly,
                    System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                try{
                    for(int i=0;i<2;i++){
                        var sample=Activator.CreateInstance(frame,Private,null,new object[]{data.Scan0,data.Stride,
                            blank.Width,blank.Height,300L*i,detector,scenes},null);
                        update.Invoke(view,new object[]{sample,300});
                        overlay.Checked=!overlay.Checked;
                        Check(Get<bool>(view.Controls["HudImage"],"Overlay")==overlay.Checked && overlay.Enabled &&
                            detail.Text.Contains("1280 × 720") && detail.Text.Contains("300 ms") &&
                            detail.Text.EndsWith((i+1)+"회") && result.Text.Contains("게임 HUD 확인 대기"),
                            "Live image, result, count and outline toggle update in the same window "+(i+1));
                    }
                }finally{blank.UnlockBits(data);}
                clear.Invoke(view,new object[]{"최소화"});
                Check(result.Text=="최소화" && detail.Text.Contains("예시") && !overlay.Enabled,
                    "Losing the source removes the last verdict");
            }
        }
        static void Samples()
        {
            foreach(var reading in new[]{HudReading.Town,HudReading.Mounted,HudReading.Inventory,HudReading.Menu,
                HudReading.NoHud,HudReading.BarMissing,HudReading.Empty,HudReading.Death}){
                var feed=new HudFeed(new HudSettings());
                feed.Publish(HudReading.Field,100,true);
                feed.Publish(reading,400,true);
                feed.Publish(reading,400,true);
                feed.Publish(reading,700,true);
                Check(feed.BlockReason(700)==null && feed.Action==HudAction.None,reading+" needs three distinct frames");
                feed.Publish(reading,1000,true);
                Check(feed.BlockReason(1000)!=null && feed.Action==(reading==HudReading.Death ? HudAction.Stop : HudAction.None),
                    reading+" applies its configured action");
                feed.Publish(HudReading.Field,1300,true);
                Check((feed.BlockReason(1300)==null)==(reading!=HudReading.Death),reading+" resumes immediately unless stopped");
            }
            var off=new HudSettings{PauseTown=false,PauseMounted=false,PauseMenu=false,PauseInventory=false,
                PauseMissing=false,Confirmations=1,StopOnDeath=false};
            foreach(var item in new[]{HudReading.Town,HudReading.Mounted,HudReading.Inventory,HudReading.Menu,
                HudReading.NoHud,HudReading.BarMissing}){
                var feed=new HudFeed(off);
                feed.Publish(item,100,false);
                Check(feed.BlockReason(100)==null && feed.BlockReason(1100)!=null,item+" optional pause respects stale frames");
            }
            var death=new HudFeed(off);
            death.Publish(HudReading.Death,10,false);
            Check(death.BlockReason(10)!=null && death.Action==HudAction.None,"Death can pause without stopping the run");
            var manual=new HudFeed(new HudSettings{AutoResume=false,Confirmations=1});
            manual.Publish(HudReading.Uncertain,0,true);
            Check(manual.BlockReason(0)!=null && manual.Action==HudAction.None,"Initial uncertainty is not a manual pause");
            manual.Publish(HudReading.Field,100,true);
            for(int i=400;i<=2200;i+=300)manual.Publish(HudReading.Uncertain,i,true);
            Check(manual.BlockReason(2399)==null && manual.Action==HudAction.None && manual.BlockReason(2400)!=null &&
                manual.Action==HudAction.Pause,"An expired combat grace requests manual resume even between frames");
            manual.Publish(HudReading.Field,2500,true);
            Check(manual.BlockReason(2500)!=null && manual.Action==HudAction.Pause,"A new field frame cannot consume a manual pause");
        }
        static void Actions()
        {
            foreach(var action in new[]{HudAction.Stop,HudAction.Pause}){
                using(var receiver=new ReceiverForm())
                using(var f=new MainForm()){
                    Get<Timer>(f,"timer").Stop();
                    var p=TestProfiles.WithRules();
                    f.Display(p,null);
                    var target=Target.ForTest(receiver.Handle);
                    var test=new TestHud{Action=action,Block="blocked"};
                    var engine=new Engine(target,p,null,()=>true){OpenHud=()=>test};
                    typeof(MainForm).GetField("target",Private).SetValue(f,target);
                    typeof(MainForm).GetField("engine",Private).SetValue(f,engine);
                    int alerts=0;
                    f.ProblemReported+=delegate{alerts++;};
                    engine.Start(0);
                    f.SampleControls(true,k=>false,100);
                    f.SampleControls(true,k=>false,200);
                    bool stopped=action==HudAction.Stop;
                    Check(engine.Count==0 && engine.Running!=stopped && Get<bool>(f,"trayPaused")!=stopped &&
                        alerts==(stopped ? 1 : 0) && test.Closed,action+" closes capture and never presses a key");
                }
            }
        }

        [STAThread] public static int Main()
        {
            try{
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Options();
                EditWhileRunning();
                Preview();
                State();
                Samples();
                Actions();
                return 0;
            }catch(Exception e){Console.Error.WriteLine("FAIL "+e);return 1;}
        }
    }
}
