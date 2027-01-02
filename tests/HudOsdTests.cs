using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace KeyWindow
{
    internal static class HudOsdTests
    {
        const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        static void Check(bool value,string label)
        {
            if(!value)throw new Exception(label);
            Console.WriteLine("PASS "+label);
        }
        static void Set(MainForm form,string name,object value)
        {
            typeof(MainForm).GetField(name,Private).SetValue(form,value);
        }
        static string Status(MainForm form)
        {
            return (string)typeof(MainForm).GetMethod("OsdText",Private).Invoke(form,null);
        }
        static void Pulse(MainForm form)
        {
            typeof(MainForm).GetMethod("TickOsd",Private).Invoke(form,new object[]{500L});
        }
        static void Routing()
        {
            using(var receiver=new ReceiverForm())
            using(var form=new MainForm()){
                ((Timer)typeof(MainForm).GetField("timer",Private).GetValue(form)).Stop();
                var target=Target.ForTest(receiver.Handle);
                var profile=TestProfiles.WithRules();
                form.Display(profile,null);
                Set(form,"target",target);
                TestHud idle=null;
                int opens=0;
                form.OpenHud=(handle,pid)=>{
                    opens++;
                    if(handle!=target.Window || pid!=target.Pid)throw new Exception("Unexpected OSD target");
                    return idle=new TestHud{Reading=HudReading.Field,Center=true};
                };
                Pulse(form);
                form.hudSettings.ShowOsd=true;
                Pulse(form);
                Check(opens==0 && typeof(MainForm).GetField("osd",Private).GetValue(form)==null,
                    "A key-test receiver never opens an overlay or a capture session");

                // Exercise the presentation path directly so no real game or foreground
                // change is needed. Only test monitors are ever assigned.
                Check(Status(form)=="사냥터  ·  입력 중지" && opens==1,
                    "Idle OSD can display a game reading without starting input");
                idle.Center=false;
                Check(Status(form)=="사냥터  ·  입력 중지" && opens==1,
                    "Switching between left and center HUD never changes OSD text");
                foreach(HudReading reading in Enum.GetValues(typeof(HudReading))){
                    idle.Reading=reading;
                    if(Status(form).Contains("HUD"))throw new Exception("Unexpected HUD label in "+reading);
                }
                idle.Reading=HudReading.Mounted;
                Check(Status(form)=="탈것 탑승 중  ·  입력 중지" && opens==1,
                    "Idle OSD follows scene changes without reopening capture or displaying HUD details");
                var original=idle;
                form.hudSettings=new HudSettings{ShowOsd=true,IntervalMs=500};
                Status(form);
                Check(opens==2 && original.Closed && !idle.Closed,"New settings invalidate the idle monitor");
                var editor=new HudSettingsDialog(form.hudSettings,()=>null);
                Set(form,"hudEditor",editor);
                var preview=typeof(HudSettingsDialog).GetField("preview",Private).GetValue(editor);
                typeof(HudPreview).GetProperty("CurrentStatus",Private).SetValue(preview,"미리보기",null);
                Check(Status(form)=="미리보기  ·  인식 테스트" && idle.Closed && opens==2,
                    "Idle OSD reuses a live preview instead of opening a second reader");
                var running=new TestHud{Reading=HudReading.Town,Block="마을",Center=true};
                var engine=new Engine(target,profile,null,()=>true){OpenHud=()=>running};
                Set(form,"engine",engine);
                engine.Start(0);
                Check(Status(form)=="마을  ·  일시정지" && idle.Closed &&
                    !running.Closed && opens==2 && engine.Count==0,"Actual input status takes priority over the preview");
                var sequence=new KeySequence{Trigger=Keys.F3,Steps={new SequenceStep{Key=Keys.A,WaitMs=100}}};
                engine.StartSequence(sequence,1);
                engine.Tick(1,true);
                Check(Status(form)=="마을  ·  연속 입력 중" && engine.PressCount(Keys.A)==1 && !engine.FourHeld,
                    "A regular HUD pause does not label a running sequence as paused");
                engine.StopSequence(sequence);
                running.Reading=HudReading.Field;
                running.Block=null;
                engine.Tick(10,false);
                Check(Status(form)=="사냥터  ·  입력 중","OSD reflects resumed input");
                profile.Stops.Remove(Keys.T);
                form.SampleControls(true,k=>false,20);
                form.SampleControls(true,k=>k==Keys.T,30);
                int count=engine.Count;
                Check(Status(form)=="귀환 보호 중  ·  일시정지" && !engine.FourHeld && !running.Closed &&
                    !((Button)editor.AcceptButton).Enabled,
                    "Manual return releases held skills while the OSD and HUD stay live");
                running.Stamp=330;
                form.SampleControls(true,k=>false,330);
                running.Reading=HudReading.Town;
                running.Block="마을";
                running.Stamp=630;
                form.SampleControls(true,k=>false,630);
                form.SampleControls(true,k=>false,690);
                running.Stamp=930;
                form.SampleControls(true,k=>false,930);
                Check(Status(form).Contains("귀환 보호 중") && engine.Count==count,
                    "The same town frame cannot be counted twice for manual return");
                running.Stamp=1230;
                form.SampleControls(true,k=>false,1230);
                Check(Status(form)=="마을  ·  일시정지" && engine.Count==count && !running.Closed && engine.Running &&
                    ((Button)editor.AcceptButton).Enabled,
                    "Three town frames end protection immediately without an intervening skill");
                running.Reading=HudReading.Field;
                running.Block=null;
                running.Stamp=1530;
                form.SampleControls(true,k=>false,1530);
                Check(Status(form)=="사냥터  ·  입력 중" && engine.FourHeld && engine.Count>count,
                    "Field re-entry resumes the original run after manual return");
                Set(form,"returnKey",Keys.F8);
                form.SampleControls(true,k=>k==Keys.F8,1600);
                count=engine.Count;
                for(int i=1;i<=25;i++){
                    running.Stamp=1600+300*i;
                    form.SampleControls(true,k=>false,running.Stamp);
                }
                Check(Status(form).Contains("귀환 보호 중") && engine.Count==count,
                    "A long cast stays protected despite continued field readings");
                running.Reading=HudReading.Town;
                running.Block="마을";
                for(int i=0;i<3;i++){
                    running.Stamp+=300;
                    form.SampleControls(true,k=>false,running.Stamp);
                }
                Check(Status(form)=="마을  ·  일시정지" && engine.Count==count && !running.Closed,
                    "A custom return key also hands a late arrival back to the town rule");
                Set(form,"trayPaused",true);
                Check(Status(form).Contains("트레이에서 재개") && opens==2,"Explicit pause retains the manual resume instruction");
                engine.Stop();
                Set(form,"trayPaused",false);
                Check(Status(form)=="미리보기  ·  인식 테스트" && opens==2,"Stopping input returns OSD to the preview");
                Set(form,"hudEditor",null);
                editor.Dispose();
                Status(form);
                form.hudSettings.Enabled=false;
                Pulse(form);
                Check(idle.Closed && running.Closed && opens==3,"Disabling recognition closes idle capture");
                form.hudSettings.Enabled=true;
                Status(form);
                form.Dispose();
                Check(idle.Closed && opens==4,"Disposing the helper releases the last idle capture");
            }
        }
        static void Layout()
        {
            Type type=typeof(HudOverlay).GetNestedType("StatusPanel",BindingFlags.NonPublic);
            using(var panel=(Form)Activator.CreateInstance(type,true)){
                var place=type.GetMethod("Place",Private);
                var style=(CreateParams)type.GetProperty("CreateParams",Private).GetValue(panel,null);
                Check(!panel.ShowInTaskbar && (style.ExStyle&0x080800A8)==0x080800A8 &&
                    (bool)type.GetProperty("ShowWithoutActivation",Private).GetValue(panel,null),
                    "OSD is topmost, non-activating, click-through and excluded from task switching");
                string text="탈것 탑승 중  ·  일시정지";
                var client=new Rectangle(-1920,29,1920,991);
                Check((bool)place.Invoke(panel,new object[]{client,120,text}) && panel.Left==-1905 && panel.Top==44 &&
                    client.Contains(panel.Bounds) && !panel.Visible,"Upper-left placement supports scaled negative display coordinates");
                using(var font=new Font("Malgun Gothic",18,FontStyle.Bold,GraphicsUnit.Pixel))
                    Check(panel.ClientSize.Width>=TextRenderer.MeasureText(text,font).Width+20,
                        "A wide game shows the complete scene and input state");
                using(var image=new Bitmap(panel.Width,panel.Height)){
                    panel.DrawToBitmap(image,new Rectangle(Point.Empty,panel.Size));
                    image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"hud-osd.png"));
                }
                var smaller=new Rectangle(100,200,300,180);
                Check((bool)place.Invoke(panel,new object[]{smaller,96,text}) && panel.Left==112 && panel.Top==212 &&
                    smaller.Contains(panel.Bounds) && !panel.Visible,"Position and width follow a moved and resized game");
                Check(!(bool)place.Invoke(panel,new object[]{new Rectangle(0,0,22,15),96,text}),
                    "A tiny visible client cannot leak OSD onto other windows");
            }
        }
        [STAThread] public static int Main()
        {
            try{
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Routing();
                Layout();
                return 0;
            }catch(Exception e){Console.Error.WriteLine("FAIL "+e);return 1;}
        }
    }
}
