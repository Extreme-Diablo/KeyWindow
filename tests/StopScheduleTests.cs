using System;
using System.Linq;
using System.Windows.Forms;

namespace KeyWindow
{
    internal static class StopScheduleTests
    {
        static void Check(bool ok,string description)
        {
            if(!ok)throw new Exception(description);
            Console.WriteLine("PASS "+description);
        }
        static void Invalid(Action action)
        {
            try{action();}
            catch(ArgumentOutOfRangeException){return;}
            throw new Exception("Invalid stop schedule accepted");
        }
        static void TestSchedule()
        {
            var timer=new StopSchedule();
            var now=new DateTime(2026,12,31,23,45,32,DateTimeKind.Local);
            const long start=5000000000L;
            Check(!timer.Armed && !timer.Due(start,now) && timer.Describe(start,now)=="예약 없음",
                "A new session has no stop deadline");
            timer.After(start,30);
            const long due=start+1800000;
            Check(timer.Armed && timer.Describe(start,now)=="00:30:00 남음" &&
                !timer.Due(due-1,now.AddDays(1)) && timer.Describe(due-1,now)=="00:00:01 남음" &&
                timer.Due(due,now.AddDays(-1)) && timer.Due(due+100,now) &&
                timer.Describe(due+100,now)=="00:00:00 남음",
                "Elapsed time ignores clock changes and stops at the exact millisecond or the next poll");
            timer.At(now,new TimeSpan(23,46,0));
            var sameDay=now.Date.AddHours(23).AddMinutes(46);
            Check(timer.Describe(start,now)=="오늘 23:46" &&
                !timer.Due(due+1,sameDay.AddTicks(-1)) && timer.Due(start,sameDay),
                "A later time today replaces the duration and checks the local clock");
            timer.At(now,new TimeSpan(0,0,0));
            var midnight=new DateTime(2027,1,1);
            Check(timer.Describe(start,now)=="내일 00:00" &&
                !timer.Due(start,midnight.AddTicks(-1)) && timer.Due(start,midnight),
                "An earlier time schedules the next day across a year boundary");
            timer.At(now,new TimeSpan(23,45,0));
            Check(!timer.Due(start,now) && timer.Describe(start,midnight)=="오늘 23:45" &&
                timer.Due(start,midnight.AddHours(23).AddMinutes(45)),
                "The current minute means tomorrow, and the label changes at midnight");
            timer.At(midnight,TimeSpan.Zero);
            Check(!timer.Due(start,midnight) && timer.Due(start,midnight.AddDays(1)),
                "Selecting exactly the current minute boundary also schedules tomorrow");
            timer.Cancel();
            Check(!timer.Armed && !timer.Due(due,now.AddDays(7)),"Cancelling removes the local stop time");
            timer.At(now,TimeSpan.Zero);
            timer.After(start,60);
            Check(timer.Describe(start,now)=="01:00:00 남음" && !timer.Due(start,midnight),
                "A duration replaces the local deadline");
            Invalid(()=>timer.After(start,0));
            Invalid(()=>timer.After(start,-1));
            Invalid(()=>timer.At(now,TimeSpan.FromMinutes(-1)));
            Invalid(()=>timer.At(now,TimeSpan.FromDays(1)));
            Invalid(()=>timer.At(now,TimeSpan.FromSeconds(1)));
            Check(timer.Describe(start,now)=="01:00:00 남음","Invalid changes preserve the previous deadline");
            timer.Cancel();
            Check(!timer.Armed && !timer.Due(start+3600000,midnight),"Cancelling removes the duration");
        }
        static void TestDialog()
        {
            using(var dialog=new StopTimeDialog(new DateTime(2026,12,31,23,45,32))){
                Check(!dialog.Visible && dialog.SelectedTime==new TimeSpan(0,15,0) &&
                    dialog.AcceptButton!=null && dialog.CancelButton!=null,
                    "The private stop-time dialog suggests a time across midnight and supports Enter and Escape");
                var choices=dialog.Controls.OfType<Choice>().ToArray();
                var hour=choices.Single(c=>c.Items.Count==24);
                var minute=choices.Single(c=>c.Items.Count==60);
                hour.SelectedIndex=23;
                minute.SelectedIndex=59;
                Check(dialog.SelectedTime==new TimeSpan(23,59,0) &&
                    hour.Items[0].ToString()=="00" && minute.Items[9].ToString()=="09",
                    "All hours and minutes can be selected with two-digit labels");
            }
        }
        [STAThread] public static int Main()
        {
            try{
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                TestSchedule();
                TestDialog();
                return 0;
            }catch(Exception e){Console.Error.WriteLine("FAIL "+e);return 1;}
        }
    }
}
