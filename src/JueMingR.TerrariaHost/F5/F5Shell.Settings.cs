namespace JueMingR.TerrariaHost.F5
{
    internal sealed partial class F5Shell
    {
        // Only a completed opening or navigation requests a fresh lease. A
        // held key, background redraw or world transition cannot replay Set.
        private void ReopenSettings(int page)
        {
            switch (page)
            {
                case 0:
                    QuickItems?.Settings.Reload();
                    processing?.Settings[0].Reload();
                    processing?.Settings[1].Reload();
                    break;
                case 1:
                    coinDeposit?.Settings.Reload();
                    processing?.Settings[2].Reload();
                    recovery?.Services.Reload();
                    if (tools != null)
                        foreach (var setting in tools.Settings) setting.Reload();
                    break;
                case 8:
                    combat?.Settings.Reload();
                    combatObservation?.Settings.Reload();
                    combatExperiments?.ReopenPage();
                    break;
                case 10:
                    recovery?.Potions.Reload();
                    recovery?.Buffs.Reload();
                    recovery?.Services.Reload();
                    break;
            }
        }
    }
}
