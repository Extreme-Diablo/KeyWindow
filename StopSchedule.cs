using System;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace KeyWindow
{
    // Durations use the helper's monotonic clock. A chosen local time follows the
    // Windows clock, even when the user changes it after setting the schedule.
    internal sealed class StopSchedule
    {
        long? endMs;
        DateTime? localEnd;
        internal bool Armed { get { return endMs.HasValue || localEnd.HasValue; } }

        internal void After(long nowMs,int minutes)
        {
            if(minutes<=0)throw new ArgumentOutOfRangeException("minutes");
            endMs=checked(nowMs+minutes*60000L);
            localEnd=null;
        }
        internal void At(DateTime now,TimeSpan timeOfDay)
        {
            if(timeOfDay<TimeSpan.Zero || timeOfDay>=TimeSpan.FromDays(1) ||
                timeOfDay.Ticks%TimeSpan.TicksPerMinute!=0)
                throw new ArgumentOutOfRangeException("timeOfDay");
            DateTime target=now.Date+timeOfDay;
            localEnd=target<=now ? target.AddDays(1) : target;
            endMs=null;
        }
        internal bool Due(long nowMs,DateTime now)
        {
            return (endMs.HasValue && nowMs>=endMs.Value) || (localEnd.HasValue && now>=localEnd.Value);
        }
        internal string Describe(long nowMs,DateTime now)
        {
            if(endMs.HasValue){
                // Round up so the countdown never displays zero before the deadline.
                long remaining=Math.Max(0,endMs.Value-nowMs);
                long seconds=remaining/1000+(remaining%1000==0 ? 0 : 1);
                return string.Format(CultureInfo.InvariantCulture,"{0:00}:{1:00}:{2:00} 남음",
                    seconds/3600,seconds/60%60,seconds%60);
            }
            if(!localEnd.HasValue)return "예약 없음";
            DateTime target=localEnd.Value;
            int days=(target.Date-now.Date).Days;
            string day=days==0 ? "오늘" : days==1 ? "내일" :
                target.ToString("M월 d일",CultureInfo.InvariantCulture);
            return day+" "+target.ToString("HH:mm",CultureInfo.InvariantCulture);
        }
        internal void Cancel()
        {
            endMs=null;
            localEnd=null;
        }
    }

    internal sealed class StopTimeDialog : Surface
    {
        readonly Choice hour,minute;
        internal TimeSpan SelectedTime { get { return new TimeSpan(hour.SelectedIndex,minute.SelectedIndex,0); } }

        internal StopTimeDialog(DateTime now)
        {
            Text="예약 중지";
            ShowInTaskbar=false;
            MinimizeBox=false;
            StartPosition=FormStartPosition.CenterParent;
            FitScreen(314,174);
            Caption(this,"중지할 시각 (24시간)",16,11,282,26,Ink,14,true);
            hour=new Choice(this,"중지할 시",16,45,100,Numbers(24));
            Caption(this,"시",124,45,24,25,Ink);
            minute=new Choice(this,"중지할 분",162,45,100,Numbers(60));
            Caption(this,"분",270,45,28,25,Ink);
            DateTime suggested=now.AddMinutes(30);
            hour.SelectedIndex=suggested.Hour;
            minute.SelectedIndex=suggested.Minute;
            Caption(this,"현재 시각과 같거나 이르면 내일 중지합니다.",16,80,282,26,Muted,13);
            var ok=ActionButton(this,"예약",122,121,84,36,delegate{DialogResult=DialogResult.OK;});
            ok.SetColors(Primary,OnColor);
            AcceptButton=ok;
            CancelButton=ActionButton(this,"취소",214,121,84,36,delegate{DialogResult=DialogResult.Cancel;});
        }
        static string[] Numbers(int count)
        {
            return Enumerable.Range(0,count).Select(i=>i.ToString("00",CultureInfo.InvariantCulture)).ToArray();
        }
    }
}
