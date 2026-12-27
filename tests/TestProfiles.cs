using System.Windows.Forms;

namespace KeyWindow
{
    // Deterministic input for timing and focus tests. It is compiled only into tests.
    internal static class TestProfiles
    {
        internal static Profile WithRules()
        {
            var p=Profile.Empty();
            p.Name="동작 테스트";
            p.Stops.Add(Keys.T);
            p.Pauses.AddRange(new[]{Keys.X,Keys.W});
            foreach(var key in new[]{Keys.D1,Keys.D2,Keys.D3,Keys.D4,Keys.E}){
                bool hold=key==Keys.D4;
                p.Rules.Add(new KeyRule{Slot=p.Rules.Count+1,Key=key,Pause=true,
                    Hold=hold,Interval=hold ? 200 : 500,RandomMs=50});
            }
            return p;
        }
    }
}
