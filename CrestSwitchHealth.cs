using System;
using GlobalEnums;

namespace CrestWheel
{
    internal static class CrestSwitchHealth
    {
        internal static void ClearAfterSwitch(string previousCrestId, PlayerData playerData,
            HeroController hero, GameManager gameManager)
        {
            if (playerData == null || hero == null || string.IsNullOrEmpty(playerData.CurrentCrestID) ||
                string.Equals(previousCrestId, playerData.CurrentCrestID, StringComparison.Ordinal)) return;

            if (gameManager != null) gameManager.QueuedBlueHealth = 0;
            hero.UpdateBlueHealth();
            hero.ResetLifebloodState();
            EventRegister.SendEvent(EventRegisterEvents.UpdateBlueHealth);
            EventRegister.SendEvent(EventRegisterEvents.HealthUpdate);
        }
    }
}
