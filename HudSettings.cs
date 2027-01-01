using System;
using System.Globalization;
using System.IO;

namespace KeyWindow
{
    internal sealed class HudSettings
    {
        internal bool Enabled=true, PauseTown=true, PauseMounted=true, PauseMissing=true;
        internal bool PauseInventory=true, PauseMenu=true, AutoResume=true, StopOnDeath=true, VerifyReturn=true;
        internal bool ShowOsd;
        internal int IntervalMs=300, Confirmations=3;

        // Display and scheduled-return preferences do not affect a running feed.
        internal bool SameMonitorSettings(HudSettings other)
        {
            return Enabled==other.Enabled && IntervalMs==other.IntervalMs && Confirmations==other.Confirmations &&
                PauseTown==other.PauseTown && PauseMounted==other.PauseMounted && PauseMissing==other.PauseMissing &&
                PauseInventory==other.PauseInventory && PauseMenu==other.PauseMenu &&
                AutoResume==other.AutoResume && StopOnDeath==other.StopOnDeath;
        }

        internal bool Pauses(HudReading reading)
        {
            switch(reading){
                case HudReading.Town: return PauseTown;
                case HudReading.Mounted: return PauseMounted;
                case HudReading.Inventory: return PauseInventory;
                case HudReading.Menu: return PauseMenu;
                case HudReading.NoHud:
                case HudReading.BarMissing: return PauseMissing;
                case HudReading.Field: return false;
                default: return true;
            }
        }

        internal static string OsdStatus(HudReading reading)
        {
            return reading==HudReading.NoHud ? "게임 화면 확인 대기" : Describe(reading);
        }

        internal static string Describe(HudReading reading)
        {
            switch(reading){
                case HudReading.Town: return "마을";
                case HudReading.Mounted: return "탈것 탑승 중";
                case HudReading.NoHud: return "게임 HUD 확인 대기";
                case HudReading.BarMissing: return "스킬바 확인 대기";
                case HudReading.Empty: return "장착 스킬 없음";
                case HudReading.Death: return "캐릭터 사망";
                case HudReading.Inventory: return "인벤토리 / 거래창";
                case HudReading.Menu: return "지도 / 메뉴";
                case HudReading.Field: return "사냥터";
                default: return "사냥터 확인 대기";
            }
        }

        // One optional, versioned line in the helper state. Never alter INPUT profiles.
        internal string Serialize()
        {
            var flags=new[]{Enabled,PauseTown,PauseMounted,PauseMissing,PauseInventory,PauseMenu,
                AutoResume,StopOnDeath,VerifyReturn};
            // Keep version 1 byte-for-byte until the optional tenth flag is needed.
            string bits=new string(Array.ConvertAll(flags,x=>x ? '1' : '0'));
            return string.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3}",ShowOsd ? 2 : 1,
                IntervalMs,Confirmations,ShowOsd ? bits+"1" : bits);
        }

        internal static HudSettings Parse(string text)
        {
            string[] parts=text.Split(',');
            int ms,n;
            bool v2=parts[0]=="2";
            if(parts.Length!=4 || (!v2 && parts[0]!="1") ||
               !int.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out ms) ||
               !int.TryParse(parts[2],NumberStyles.None,CultureInfo.InvariantCulture,out n) ||
               ms<100 || ms>1000 || n<1 || n>5 || parts[3].Length!=(v2 ? 10 : 9) ||
               parts[3].Trim('0','1').Length!=0)throw new InvalidDataException("화면 인식 설정을 확인하세요.");
            string f=parts[3];
            return new HudSettings{IntervalMs=ms,Confirmations=n,Enabled=f[0]=='1',PauseTown=f[1]=='1',
                PauseMounted=f[2]=='1',PauseMissing=f[3]=='1',PauseInventory=f[4]=='1',PauseMenu=f[5]=='1',
                AutoResume=f[6]=='1',StopOnDeath=f[7]=='1',VerifyReturn=f[8]=='1',ShowOsd=v2 && f[9]=='1'};
        }
    }
}
