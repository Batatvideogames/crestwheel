using BepInEx.Bootstrap;
using BepInEx.Logging;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace CrestWheel
{
    internal sealed class RandomizerCompatibility
    {
        internal const string RandomizerGuid = "moriko.silksong.randomizer";

        private readonly ManualLogSource log;

        private bool initialized;
        private bool randomizerDetected;
        private BepInEx.BaseUnityPlugin randomizerPlugin;
        private bool available;
        private bool initializationWarningLogged;
        private bool invocationWarningLogged;

        private PropertyInfo saveStateInstanceProperty;
        private MethodInfo isRandomizedMethod;
        private FieldInfo receivedItemsField;
        private object crestItemType;
        private PropertyInfo cursedCrestActiveProperty;
        private MethodInfo removeUnreceivedSilkspearMethod;

        private object snapshotSaveState;
        private bool snapshotStateKnown;
        private bool snapshotCrestsRandomized;
        private HashSet<string> snapshotReceivedItems =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        internal RandomizerCompatibility(ManualLogSource log)
        {
            this.log = log;
        }

        private bool RandomizerActive => randomizerDetected &&
            (randomizerPlugin == null || randomizerPlugin.enabled);

        internal void RefreshSnapshot()
        {
            EnsureInitialized();
            snapshotSaveState = null;
            snapshotStateKnown = false;
            snapshotCrestsRandomized = false;
            snapshotReceivedItems.Clear();

            if (!available || !RandomizerActive)
            {
                return;
            }

            try
            {
                snapshotSaveState = saveStateInstanceProperty.GetValue(null);
                if (snapshotSaveState == null)
                {
                    return;
                }

                snapshotCrestsRandomized = (bool)isRandomizedMethod.Invoke(
                    snapshotSaveState,
                    new[] { crestItemType }
                );
                snapshotStateKnown = true;
                if (!snapshotCrestsRandomized)
                {
                    return;
                }

                IEnumerable received =
                    receivedItemsField.GetValue(snapshotSaveState) as IEnumerable;
                if (received == null)
                {
                    return;
                }

                foreach (object item in received)
                {
                    if (item is string itemName &&
                        !string.IsNullOrEmpty(itemName))
                    {
                        snapshotReceivedItems.Add(itemName);
                    }
                }
            }
            catch (Exception ex)
            {
                LogInvocationWarning("couldn't check which crests you've received", ex);
                snapshotSaveState = null;
                snapshotStateKnown = false;
                snapshotCrestsRandomized = false;
                snapshotReceivedItems.Clear();
            }
        }

        internal bool IsCrestOwned(ToolCrest crest)
        {
            if (crest == null)
            {
                return true;
            }

            string itemName = GetRandomizerItemName(crest.name);
            if (itemName == null)
            {
                // Custom crests use their own unlock checks
                return true;
            }

            if (RandomizerActive &&
                (!available || !snapshotStateKnown))
            {
                // Keep randomized crests locked if we can't check ownership
                return false;
            }

            if (!snapshotCrestsRandomized)
            {
                return true;
            }

            return snapshotReceivedItems.Contains(itemName);
        }

        internal bool IsSwitchBlocked()
        {
            EnsureInitialized();
            if (!RandomizerActive || !available || cursedCrestActiveProperty == null)
            {
                return false;
            }

            try
            {
                return (bool)cursedCrestActiveProperty.GetValue(null);
            }
            catch (Exception ex)
            {
                LogInvocationWarning("couldn't check for a Cursed Crest trap", ex);
                return false;
            }
        }

        internal void AfterCrestEquipped()
        {
            EnsureInitialized();
            if (!RandomizerActive ||
                removeUnreceivedSilkspearMethod == null)
            {
                return;
            }

            try
            {
                removeUnreceivedSilkspearMethod.Invoke(null, null);
            }
            catch (Exception ex)
            {
                LogInvocationWarning(
                    "couldn't remove Silk Spear before you've received it",
                    ex
                );
            }
        }

        private void EnsureInitialized()
        {
            if (initialized)
            {
                return;
            }

            if (!Chainloader.PluginInfos.TryGetValue(
                RandomizerGuid,
                out BepInEx.PluginInfo pluginInfo))
            {
                // The randomizer might still be loading
                return;
            }

            randomizerDetected = true;
            if (pluginInfo?.Instance == null)
            {
                return;
            }

            initialized = true;
            randomizerPlugin = pluginInfo.Instance;

            try
            {
                Assembly assembly = pluginInfo.Instance.GetType().Assembly;
                Type saveStateType = assembly.GetType(
                    "SilksongRandomizer.SaveState",
                    true
                );
                Type itemType = assembly.GetType(
                    "SilksongRandomizer.ItemType",
                    true
                );
                Type trapManagerType = assembly.GetType(
                    "SilksongRandomizer.TrapManager",
                    false
                );
                Type toolPatchesType = assembly.GetType(
                    "SilksongRandomizer.Patches.ToolPatches",
                    false
                );

                saveStateInstanceProperty = saveStateType.GetProperty(
                    "Instance",
                    BindingFlags.Public | BindingFlags.Static
                );
                isRandomizedMethod = saveStateType.GetMethod(
                    "IsRandomized",
                    BindingFlags.Public | BindingFlags.Instance,
                    null,
                    new[] { itemType },
                    null
                );
                receivedItemsField = saveStateType.GetField(
                    "receivedItems",
                    BindingFlags.Public | BindingFlags.Instance
                );
                crestItemType = Enum.Parse(itemType, "Crest");
                cursedCrestActiveProperty = trapManagerType?.GetProperty(
                    "IsCursedCrestActive",
                    BindingFlags.Public |
                    BindingFlags.NonPublic |
                    BindingFlags.Static
                );
                removeUnreceivedSilkspearMethod = toolPatchesType?.GetMethod(
                    "RemoveUnreceivedSilkspearFromCrests",
                    BindingFlags.Public |
                    BindingFlags.NonPublic |
                    BindingFlags.Static,
                    null,
                    Type.EmptyTypes,
                    null
                );

                available = saveStateInstanceProperty != null &&
                            isRandomizedMethod != null &&
                            receivedItemsField != null &&
                            crestItemType != null;

                if (available)
                {
                    log.LogInfo("Silksong Randomizer detected");
                }
                else
                {
                    LogInitializationWarning(
                        "this randomizer build is missing the crest data we need"
                    );
                }
            }
            catch (Exception ex)
            {
                available = false;
                LogInitializationWarning(ex.Message);
            }
        }

        private static string GetRandomizerItemName(string internalName)
        {
            if (string.IsNullOrEmpty(internalName))
            {
                return null;
            }

            if (internalName.StartsWith(
                "Hunter",
                StringComparison.OrdinalIgnoreCase))
            {
                return "Crest: Hunter";
            }

            switch (internalName)
            {
                case "Seafarer":
                case "Seafarer_v2":
                    return "Progressive Seafarer Crest";
                case "Warrior":
                    return "Crest: Beast";
                case "Toolmaster":
                    return "Crest: Architect";
                case "Spell":
                    return "Crest: Shaman";
                case "Wanderer":
                case "Reaper":
                case "Witch":
                    return "Crest: " + internalName;
                default:
                    return null;
            }
        }

        private void LogInitializationWarning(string reason)
        {
            if (initializationWarningLogged)
            {
                return;
            }

            initializationWarningLogged = true;
            log.LogWarning(
                "Couldn't read Silksong Randomizer's crest data. Randomized crests will stay locked: " +
                reason
            );
        }

        private void LogInvocationWarning(string operation, Exception ex)
        {
            if (invocationWarningLogged)
            {
                return;
            }

            invocationWarningLogged = true;
            log.LogWarning(
                $"Silksong Randomizer: {operation}: {ex.Message}"
            );
        }
    }
}
