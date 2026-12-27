using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace KeyWindow
{
    // The injected finder returns only a private, hidden window owned by this test.
    internal static class StartupTests
    {
        sealed class Receiver : NativeWindow, IDisposable
        {
            internal int Downs, Ups;
            internal bool Activated;
            internal Receiver()
            {
                CreateHandle(new CreateParams { Style=unchecked((int)0x80000000), ExStyle=0x08000080 });
            }
            protected override void WndProc(ref Message m)
            {
                if(m.Msg==7 || (m.Msg==6 && (m.WParam.ToInt64()&65535)!=0))Activated=true;
                if(m.Msg==0x100 || m.Msg==0x101){
                    if(m.Msg==0x100)Downs++;else Ups++;
                    m.Result=IntPtr.Zero;
                    return;
                }
                base.WndProc(ref m);
            }
            public void Dispose(){if(Handle!=IntPtr.Zero)DestroyHandle();}
        }

        static T Field<T>(MainForm f,string name)
        {
            return (T)typeof(MainForm).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(f);
        }
        static MainForm Launch(string path,Func<string,Target> finder)
        {
            var f=new MainForm(path,finder);
            Field<Timer>(f,"timer").Stop();
            if(f.Handle==IntPtr.Zero || f.Visible)throw new Exception("Expected invisible test form");
            Application.DoEvents();
            return f;
        }
        static void Check(bool value,string description)
        {
            if(!value)throw new Exception(description);
            Console.WriteLine("PASS "+description);
        }
        static void TestDefault(string state)
        {
            int calls=0;
            string requested=null;
            using(var r=new Receiver())
            using(var f=Launch(state,delegate(string title){
                requested=title;calls++;return Target.ForTest(r.Handle);
            })){
                var target=Field<Target>(f,"target");
                Check(f.ShowIcon && f.Icon!=null && f.Icon.Width==32 && f.Icon.Height==32,
                      "Embedded window icon loads without an external ICO file");
                Check(calls==1 && requested=="디아블로 IV" && target!=null && target.Window==r.Handle &&
                      Field<Button>(f,"run").Enabled,"Startup binds the default title exactly once");
                Check(Field<Engine>(f,"engine")==null && r.Downs==0 && r.Ups==0 && !r.Activated,
                      "Startup binding sends no keys and does not activate the target");
                f.SampleControls(true,k=>k==Keys.F1,0);
                f.SampleControls(true,k=>k==Keys.F1,140);
                f.SampleControls(true,k=>false,160);
                Application.DoEvents();
                Check(Field<Engine>(f,"engine")==null && r.Downs==0 && r.Ups==0,
                      "Start key held across launch must be released before a new press");
                f.SampleControls(true,k=>k==Keys.F1,180);
                Application.DoEvents();
                Check(Field<Engine>(f,"engine").Running && r.Downs>0,"Fresh start press reaches the bound test window");
                f.SampleControls(false,k=>k==Keys.F2,200);
                Application.DoEvents();
                Check(Field<Engine>(f,"engine").Running && r.Downs>r.Ups && !r.Activated,
                      "An automatically bound target ignores F2 in another app");
                f.SampleControls(true,k=>false,220);
                f.SampleControls(true,k=>k==Keys.F2,240);
                Application.DoEvents();
                Check(!Field<Engine>(f,"engine").Running && r.Downs==r.Ups && !r.Activated,
                      "Fresh F2 in the bound window releases all keys without changing focus");
                f.Display(Profile.Empty(),null);
                f.SampleControls(true,k=>false,400);
                Check(calls==1 && Field<Target>(f,"target")==null && !Field<Button>(f,"run").Enabled,
                      "Changing profile clears the target without a new startup search");
            }
        }
        static void TestUnavailable(string state,bool throws)
        {
            int calls=0;
            using(var f=Launch(state,delegate(string title){
                calls++;
                if(throws)throw new InvalidOperationException("Multiple test windows");
                return null;
            })){
                f.SampleControls(true,k=>false,0);
                f.SampleControls(true,k=>k==Keys.F1,800);
                Check(calls==1 && Field<Target>(f,"target")==null && Field<Engine>(f,"engine")==null &&
                      !Field<Button>(f,"run").Enabled && Field<Button>(f,"game").Enabled,
                      throws ? "Finder error leaves manual binding available" : "No target leaves manual binding available");
            }
        }
        static void TestRestored(string state,string ini)
        {
            var profile=Profile.Default();
            profile.Window="Diablo IV";
            profile.Start=Keys.F8;
            profile.Save(ini);
            new WindowSession{Position=new Point(40,40),LastIni=ini}.Save(state);
            int calls=0;
            string requested=null;
            using(var r=new Receiver())
            using(var f=Launch(state,delegate(string title){
                requested=title;calls++;return Target.ForTest(r.Handle);
            })){
                Check(f.Text==Path.GetFileNameWithoutExtension(ini) && f.ReadEditor().Start==Keys.F8 &&
                      calls==1 && requested=="Diablo IV" && Field<Target>(f,"target").Window==r.Handle,
                      "Startup searches after restoring the English profile");
                f.SampleControls(false,k=>false,0);
                f.SampleControls(true,k=>k==Keys.F8,120);
                Application.DoEvents();
                Check(Field<Engine>(f,"engine")==null && r.Downs==0 && r.Ups==0 && !r.Activated,
                      "Focus change with the restored start key already pressed stays idle");
            }
        }
        [STAThread] public static int Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Startup-"+Guid.NewGuid().ToString("N"));
            string state=Path.Combine(dir,"KeyWindow.state");
            string ini=Path.Combine(dir,"English.ini");
            Directory.CreateDirectory(dir);
            try{
                TestDefault(state);
                TestUnavailable(state,false);
                TestUnavailable(state,true);
                TestRestored(state,ini);
                return 0;
            }catch(Exception e){Console.Error.WriteLine("FAIL "+e);return 1;}
            finally{
                if(File.Exists(ini))File.Delete(ini);
                if(File.Exists(state))File.Delete(state);
                string log=Path.Combine(dir,"log");
                if(Directory.Exists(log)){
                    foreach(string file in Directory.GetFiles(log,"*.log"))File.Delete(file);
                    Directory.Delete(log,false);
                }
                Directory.Delete(dir,false);
            }
        }
    }
}
