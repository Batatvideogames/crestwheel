using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using GlobalEnums;
using InControl;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace CrestWheel
{
    public enum ControllerActivationButton
    {
        Disabled,
        LeftStickButton,
        RightStickButton,
        DPadUp,
        DPadDown,
        DPadLeft,
        DPadRight,
        LeftTrigger,
        RightTrigger,
        LeftBumper,
        RightBumper,
        Action1,
        Action2,
        Action3,
        Action4,
        Action5,
        Action6,
        Action7,
        Action8,
        Action9,
        Action10,
        Action11,
        Action12,
        Back,
        Start,
        Select,
        Options,
        Pause,
        Menu,
        View,
        Share,
        Home,
        Plus,
        Minus,
        Create,
        Capture,
        TouchPadButton,
        Paddle1,
        Paddle2,
        Paddle3,
        Paddle4,
        Command,
        LeftCommand,
        RightCommand,
    }

    public enum ControllerSelectionInput
    {
        RightStick,
        LeftStick,
        DPad,
        None,
    }

    internal enum ActivationSource
    {
        None,
        Controller,
        Keyboard,
    }

    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [BepInDependency(RandomizerCompatibility.RandomizerGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class CrestWheelPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "moriko.silksong.crestwheel";
        public const string PluginName = "Crest Wheel";
        public const string PluginVersion = "1.1.4";

        private const float OpeningAnimationDuration = 0.25f;

        internal static CrestWheelPlugin Instance { get; private set; }
        internal static ManualLogSource Log { get; private set; }

        /// <summary>
        /// Adds the ability to add modded crest to the wheel, after the vanilla crests. 
        /// </summary>
        /// <param name="crestName">The crest's name (ToolCrest.name)</param>
        public static void RegisterCrest(string crestName)
        {
            if (string.IsNullOrEmpty(crestName) ||
                GetFixedCrestSlotIndex(crestName) >= 0)
            {
                return;
            }

            string[] names = new string[FixedCrestSlotNames.Length + 1];
            FixedCrestSlotNames.CopyTo(names, 0);
            names[names.Length - 1] = crestName;
            FixedCrestSlotNames = names;
        }

        // Clockwise from the top, with all Hunter upgrades in the same slot.
        // Crests registered by other mods are added to the end
        private static string[] FixedCrestSlotNames =
        {
            "Hunter",
            "Wanderer",
            "Reaper",
            "Warrior",
            "Toolmaster",
            "Witch",
            "Spell",
            "Seafarer",
        };

        private static readonly FieldInfo InputActionsField =
            typeof(InputHandler).GetField(
                "inputActions",
                BindingFlags.Instance |
                BindingFlags.Public |
                BindingFlags.NonPublic
            );
        private static readonly FieldInfo InputBlockersField =
            typeof(HeroController).GetField(
                "inputBlockers",
                BindingFlags.Instance | BindingFlags.NonPublic
            );
        private static readonly FieldInfo HeroRendererField =
            typeof(HeroController).GetField(
                "renderer",
                BindingFlags.Instance | BindingFlags.NonPublic
            );

        private readonly List<CrestEntry> entries = new List<CrestEntry>();

        private ConfigEntry<bool> enabledConfig;
        private ConfigEntry<ControllerActivationButton>
            controllerActivationButtonConfig;
        private ConfigEntry<ControllerSelectionInput>
            controllerSelectionInputConfig;
        private ConfigEntry<float> activationHoldDurationConfig;
        private ConfigEntry<float> deadzoneConfig;
        private ConfigEntry<Key> keyboardActivationKeyConfig;
        private ConfigEntry<Key> keyboardUpKeyConfig;
        private ConfigEntry<Key> keyboardDownKeyConfig;
        private ConfigEntry<Key> keyboardLeftKeyConfig;
        private ConfigEntry<Key> keyboardRightKeyConfig;
        private ConfigEntry<Key> keyboardCancelKeyConfig;
        private ConfigEntry<float> wheelScaleConfig;
        private ConfigEntry<float> backgroundDimConfig;
        private ConfigEntry<int> settingsRevisionConfig;

        private RandomizerCompatibility randomizer;
        private CrestWheelView view;
        private HeroController blockedHero;
        private InputDevice activationDevice;
        private InputControl activationControl;
        private ActivationSource activationSource;

        private bool isOpen;
        private bool isActivationPending;
        private bool hasAimed;
        private Vector2 lastDigitalDirection;
        private int lastDigitalIndex = -1;
        private int lastDigitalTurn;
        private int selectedIndex;
        private int equippedIndex;
        private float openProgress;
        private float activationHeldTime;
        private bool keyboardActivationPressed;
        private bool keyboardActivationWasPressed;
        private bool keyboardActivationWasReleased;
        private bool keyboardCancelPressed;
        private bool keyboardCancelWasPressed;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            enabledConfig = Config.Bind(
                "General",
                "Enabled",
                true,
                "Enable the crest wheel."
            );
            controllerActivationButtonConfig = Config.Bind(
                "Controller",
                "Activation Button",
                ControllerActivationButton.LeftStickButton,
                "Controller button held to open the wheel and released to equip. Set Disabled for keyboard-only use."
            );
            activationHoldDurationConfig = Config.Bind(
                "Controller",
                "Hold Duration",
                0.25f,
                new ConfigDescription(
                    "Minimum time the configured controller button or keyboard key must be held before release can equip a crest. Set to 0 for immediate flick switching.",
                    new AcceptableValueRange<float>(0.0f, 5.0f)
                )
            );
            controllerSelectionInputConfig = Config.Bind(
                "Controller",
                "Selection Input",
                ControllerSelectionInput.RightStick,
                "Controller input used to aim around the wheel."
            );
            deadzoneConfig = Config.Bind(
                "Controller",
                "Selection Deadzone",
                0.45f,
                new ConfigDescription(
                    "How far an analog selection stick must move before a crest is selected.",
                    new AcceptableValueRange<float>(0.15f, 0.90f)
                )
            );
            keyboardActivationKeyConfig = Config.Bind(
                "Keyboard",
                "Activation Key",
                Key.Control,
                "Keyboard key held to open the wheel and released to equip. Set None to disable keyboard activation."
            );
            keyboardUpKeyConfig = Config.Bind(
                "Keyboard",
                "Selection Up",
                Key.W,
                "Keyboard key used to aim upward."
            );
            keyboardDownKeyConfig = Config.Bind(
                "Keyboard",
                "Selection Down",
                Key.S,
                "Keyboard key used to aim downward."
            );
            keyboardLeftKeyConfig = Config.Bind(
                "Keyboard",
                "Selection Left",
                Key.A,
                "Keyboard key used to aim left."
            );
            keyboardRightKeyConfig = Config.Bind(
                "Keyboard",
                "Selection Right",
                Key.D,
                "Keyboard key used to aim right."
            );
            keyboardCancelKeyConfig = Config.Bind(
                "Keyboard",
                "Cancel Key",
                Key.Escape,
                "Keyboard key that closes the wheel without switching. Set None to rely on the game's normal cancel binding."
            );
            wheelScaleConfig = Config.Bind(
                "Appearance",
                "Wheel Scale",
                1.0f,
                new ConfigDescription(
                    "Scale of the crest wheel.",
                    new AcceptableValueRange<float>(0.65f, 1.50f)
                )
            );
            backgroundDimConfig = Config.Bind(
                "Appearance",
                "Background Dimming",
                0.24f,
                new ConfigDescription(
                    "Opacity of the screen dim behind the wheel.",
                    new AcceptableValueRange<float>(0.0f, 0.80f)
                )
            );
            settingsRevisionConfig = Config.Bind(
                "Internal",
                "Settings Revision",
                0,
                "Tracks which default settings updates have been applied"
            );

            if (settingsRevisionConfig.Value < 1)
            {
                // Update old defaults without changing custom settings
                if (Mathf.Approximately(backgroundDimConfig.Value, 0.42f))
                {
                    backgroundDimConfig.Value = 0.24f;
                }

                settingsRevisionConfig.Value = 1;
                Config.Save();
            }

            if (settingsRevisionConfig.Value < 2)
            {
                // Switch untouched bindings to Ctrl + WASD
                bool hasOriginalKeyboardDefaults =
                    keyboardActivationKeyConfig.Value == Key.LeftControl &&
                    keyboardUpKeyConfig.Value == Key.UpArrow &&
                    keyboardDownKeyConfig.Value == Key.DownArrow &&
                    keyboardLeftKeyConfig.Value == Key.LeftArrow &&
                    keyboardRightKeyConfig.Value == Key.RightArrow;
                if (hasOriginalKeyboardDefaults)
                {
                    keyboardActivationKeyConfig.Value = Key.Control;
                    keyboardUpKeyConfig.Value = Key.W;
                    keyboardDownKeyConfig.Value = Key.S;
                    keyboardLeftKeyConfig.Value = Key.A;
                    keyboardRightKeyConfig.Value = Key.D;
                }

                settingsRevisionConfig.Value = 2;
                Config.Save();
            }

            randomizer = new RandomizerCompatibility(Logger);

            if (InputActionsField == null)
            {
                Logger.LogWarning(
                    "Couldn't read the game's cancel button (InputHandler.inputActions). Use the wheel's own controls to close it"
                );
            }

            Logger.LogInfo(
                $"{PluginName} {PluginVersion} loaded. Controller: " +
                $"{controllerActivationButtonConfig.Value} + " +
                $"{controllerSelectionInputConfig.Value}. Keyboard: " +
                $"{keyboardActivationKeyConfig.Value} + " +
                $"{keyboardUpKeyConfig.Value}/" +
                $"{keyboardLeftKeyConfig.Value}/" +
                $"{keyboardDownKeyConfig.Value}/" +
                $"{keyboardRightKeyConfig.Value}; " +
                $"hold duration: {GetActivationHoldDuration():0.00}s."
            );
        }

        private void Update()
        {
            RefreshKeyboardState();
            HeroActions actions = GetHeroActions();

            if (!enabledConfig.Value)
            {
                CloseWheel();
                return;
            }

            if (!isOpen)
            {
                if (!CanOpenNow())
                {
                    CancelPendingActivation();
                    return;
                }

                if (isActivationPending)
                {
                    if (WasActivationReleased() || !IsActivationPressed())
                    {
                        CancelPendingActivation();
                        return;
                    }

                    activationHeldTime += Time.unscaledDeltaTime;
                    if (activationHeldTime >= GetActivationHoldDuration())
                    {
                        isActivationPending = false;
                        activationHeldTime = 0f;
                        if (!TryOpenWheel())
                        {
                            ClearActivationSource();
                        }
                    }
                    return;
                }

                // Require a fresh press after menus, transitions or blocked input
                if (TryGetPressedControllerActivation(
                    out InputDevice activeDevice,
                    out InputControl activeControl))
                {
                    BeginActivation(
                        ActivationSource.Controller,
                        activeDevice,
                        activeControl
                    );
                }
                else if (keyboardActivationWasPressed)
                {
                    BeginActivation(
                        ActivationSource.Keyboard,
                        null,
                        null
                    );
                }
                return;
            }

            openProgress = Mathf.MoveTowards(
                openProgress,
                1f,
                Time.unscaledDeltaTime / OpeningAnimationDuration
            );
            view?.SetOpenProgress(openProgress);

            if (!CanRemainOpen())
            {
                CloseWheel();
                return;
            }

            UpdateSelection(GetSelectionInput());

            if (keyboardCancelWasPressed || WasNativeCancelPressed(actions))
            {
                CloseWheel();
                return;
            }

            if (WasActivationReleased() || !IsActivationPressed())
            {
                // Don't wait for the animation when flicking to a crest
                if (hasAimed)
                {
                    ConfirmSelection();
                }
                else
                {
                    CloseWheel();
                }
                return;
            }
        }

        private void RefreshKeyboardState()
        {
            bool previousActivation = keyboardActivationPressed;
            keyboardActivationPressed = IsKeyboardKeyPressed(
                keyboardActivationKeyConfig?.Value ?? Key.None
            );
            keyboardActivationWasPressed =
                keyboardActivationPressed && !previousActivation;
            keyboardActivationWasReleased =
                !keyboardActivationPressed && previousActivation;

            bool previousCancel = keyboardCancelPressed;
            keyboardCancelPressed = IsKeyboardKeyPressed(
                keyboardCancelKeyConfig?.Value ?? Key.None
            );
            keyboardCancelWasPressed =
                keyboardCancelPressed && !previousCancel;
        }

        private static bool IsKeyboardKeyPressed(Key key)
        {
            if (key == Key.None)
            {
                return false;
            }

            try
            {
                return InputManager.KeyboardProvider != null &&
                       InputManager.KeyboardProvider.GetKeyIsPressed(key);
            }
            catch
            {
                return false;
            }
        }

        private void BeginActivation(
            ActivationSource source,
            InputDevice device,
            InputControl control)
        {
            activationSource = source;
            activationDevice = device;
            activationControl = control;
            activationHeldTime = 0f;

            if (GetActivationHoldDuration() <= 0f)
            {
                if (!TryOpenWheel())
                {
                    ClearActivationSource();
                }
            }
            else
            {
                isActivationPending = true;
            }
        }

        private bool TryGetPressedControllerActivation(
            out InputDevice device,
            out InputControl control)
        {
            device = null;
            control = null;

            InputControlType controlType =
                GetControllerActivationControlType();
            if (controlType == InputControlType.None)
            {
                return false;
            }

            try
            {
                InputDevice activeDevice = InputManager.ActiveDevice;
                if (activeDevice == null)
                {
                    return false;
                }

                InputControl activeControl = activeDevice[controlType];
                if (activeControl == null || !activeControl.WasPressed)
                {
                    return false;
                }

                device = activeDevice;
                control = activeControl;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private InputControlType GetControllerActivationControlType()
        {
            ControllerActivationButton button =
                controllerActivationButtonConfig?.Value ??
                ControllerActivationButton.LeftStickButton;
            if (button == ControllerActivationButton.Disabled)
            {
                return InputControlType.None;
            }

            return Enum.TryParse(
                button.ToString(),
                out InputControlType controlType)
                ? controlType
                : InputControlType.LeftStickButton;
        }

        private Vector2 GetSelectionInput()
        {
            Vector2 keyboard = GetKeyboardSelectionInput();
            Vector2 controller = Vector2.zero;

            try
            {
                InputDevice device = activationDevice ??
                    InputManager.ActiveDevice;
                if (device != null)
                {
                    switch (controllerSelectionInputConfig?.Value ??
                            ControllerSelectionInput.RightStick)
                    {
                        case ControllerSelectionInput.LeftStick:
                            controller = device.LeftStick.Vector;
                            break;
                        case ControllerSelectionInput.DPad:
                            controller = device.DPad.Vector;
                            break;
                        case ControllerSelectionInput.None:
                            controller = Vector2.zero;
                            break;
                        default:
                            controller = device.RightStick.Vector;
                            break;
                    }
                }
            }
            catch
            {
                controller = Vector2.zero;
            }

            return keyboard.sqrMagnitude >= controller.sqrMagnitude
                ? keyboard
                : controller;
        }

        private Vector2 GetKeyboardSelectionInput()
        {
            float x = 0f;
            float y = 0f;
            if (IsKeyboardKeyPressed(
                keyboardLeftKeyConfig?.Value ?? Key.A))
            {
                x -= 1f;
            }
            if (IsKeyboardKeyPressed(
                keyboardRightKeyConfig?.Value ?? Key.D))
            {
                x += 1f;
            }
            if (IsKeyboardKeyPressed(
                keyboardDownKeyConfig?.Value ?? Key.S))
            {
                y -= 1f;
            }
            if (IsKeyboardKeyPressed(
                keyboardUpKeyConfig?.Value ?? Key.W))
            {
                y += 1f;
            }
            return new Vector2(x, y);
        }

        private static bool WasNativeCancelPressed(HeroActions actions)
        {
            try
            {
                return actions != null && actions.MenuCancel.WasPressed;
            }
            catch
            {
                return false;
            }
        }

        private void LateUpdate()
        {
            if (isOpen && blockedHero != null)
            {
                view?.SetWorldCenter(GetHeroCenter(blockedHero));
            }
        }

        private void OnDisable()
        {
            CloseWheel();
        }

        private void OnDestroy()
        {
            CloseWheel();
            view?.Dispose();
            view = null;

            if (ReferenceEquals(Instance, this))
            {
                Instance = null;
                Log = null;
            }
        }

        private bool TryOpenWheel()
        {
            if (isOpen || !CanOpenNow())
            {
                return false;
            }

            try
            {
                BuildFixedCrestSlots();
                if (entries.Count != FixedCrestSlotNames.Length)
                {
                    return false;
                }

                PlayerData playerData = PlayerData.instance;
                equippedIndex = FindEntryIndex(playerData.CurrentCrestID);
                if (equippedIndex < 0 || !entries[equippedIndex].IsOwned)
                {
                    // Don't open the wheel if the equipped crest is unavailable
                    return false;
                }

                selectedIndex = equippedIndex;
                hasAimed = false;
                lastDigitalDirection = Vector2.zero;
                lastDigitalIndex = -1;
                lastDigitalTurn = 0;
                openProgress = 0f;

                blockedHero = HeroController.instance;
                blockedHero.AddInputBlocker(this);
                blockedHero.move_input = 0f;
                blockedHero.vertical_input = 0f;

                if (view == null)
                {
                    view = new CrestWheelView();
                }

                view.Show(
                    entries,
                    equippedIndex,
                    selectedIndex,
                    false,
                    wheelScaleConfig.Value,
                    backgroundDimConfig.Value
                );
                view.SetWorldCenter(GetHeroCenter(blockedHero));

                isOpen = true;
                return true;
            }
            catch (Exception ex)
            {
                Logger.LogError($"Could not open the crest wheel: {ex}");
                ReleaseInputBlocker();
                ClearActivationSource();
                view?.Hide();
                entries.Clear();
                isOpen = false;
                return false;
            }
        }

        private void UpdateSelection(Vector2 input)
        {
            float deadzone = Mathf.Clamp(deadzoneConfig.Value, 0.15f, 0.90f);
            if (input.sqrMagnitude < deadzone * deadzone || entries.Count == 0)
            {
                lastDigitalDirection = Vector2.zero;
                if (hasAimed)
                {
                    hasAimed = false;
                    view?.SetSelection(
                        selectedIndex,
                        equippedIndex,
                        false
                    );
                }
                return;
            }

            float clockwiseFromTop = Mathf.Repeat(
                90f - Mathf.Atan2(input.y, input.x) * Mathf.Rad2Deg,
                360f
            );
            int index = Mathf.RoundToInt(
                clockwiseFromTop / (360f / entries.Count)
            ) % entries.Count;

            if (entries.Count > 8 && IsDigitalSelectionInput())
            {
                if (!TrySelectDigitalSlot(input, ref index))
                {
                    return;
                }
            }
            else
            {
                lastDigitalDirection = Vector2.zero;
            }

            bool changed = index != selectedIndex || !hasAimed;
            selectedIndex = index;
            hasAimed = true;

            if (changed)
            {
                view?.SetSelection(selectedIndex, equippedIndex, true);
            }
        }

        // Keyboard and d-pad only have 8 directions, so with more than 8 crests, the logic is altered. 
        // Now moving to the next direction around via key presses, moves one slot at a time. (down to down+left)
        private bool TrySelectDigitalSlot(Vector2 input, ref int index)
        {
            Vector2 direction = new Vector2(
                DigitalAxis(input.x),
                DigitalAxis(input.y)
            );
            Vector2 previous = lastDigitalDirection;
            lastDigitalDirection = direction;

            if (direction == previous)
            {
                // If you still hold the button, you stay on the slot that was picked.
                if (hasAimed && lastDigitalIndex >= 0)
                {
                    index = lastDigitalIndex;
                }
                return true;
            }

            float angle = DirectionAngle(direction);
            float turn = previous == Vector2.zero
                ? 0f
                : Mathf.DeltaAngle(DirectionAngle(previous), angle);

            if (turn == 0f || Mathf.Abs(turn) > 45.01f)
            {
                // A new button press, moves them to the next nearest crest so movement is smooth.
                if (index == lastDigitalIndex)
                {
                    index = NextNearestSlot(angle, index);
                }
                lastDigitalTurn = 0;
            }
            else
            {
                int turnSign = turn > 0f ? 1 : -1;

                // Letting go of one key causes it to go back to the direction which the other key is being held.
                if (IsReleasingDiagonal(previous, direction) &&
                    turnSign != lastDigitalTurn)
                {
                    return false;
                }

                // Step one slot towards the nearest slot to the new direction
                int current = lastDigitalIndex >= 0
                    ? lastDigitalIndex
                    : selectedIndex;
                int steps = ShortestSlotSteps(current, index);
                if (Mathf.Abs(steps) > 1)
                {
                    index = (current + (steps > 0 ? 1 : -1) + entries.Count) %
                            entries.Count;
                }
                lastDigitalTurn = turnSign;
            }

            lastDigitalIndex = index;
            return true;
        }

        private int ShortestSlotSteps(int from, int to)
        {
            int steps = ((to - from) % entries.Count + entries.Count) %
                        entries.Count;
            if (steps > entries.Count / 2)
            {
                steps -= entries.Count;
            }
            return steps;
        }

        private bool IsDigitalSelectionInput()
        {
            if (GetKeyboardSelectionInput().sqrMagnitude > 0f)
            {
                return true;
            }

            return controllerSelectionInputConfig != null &&
                   controllerSelectionInputConfig.Value ==
                   ControllerSelectionInput.DPad;
        }

        private static float DigitalAxis(float value)
        {
            if (value > 0.3f)
            {
                return 1f;
            }

            if (value < -0.3f)
            {
                return -1f;
            }

            return 0f;
        }

        private static bool IsReleasingDiagonal(Vector2 previous, Vector2 current)
        {
            if (previous.x == 0f || previous.y == 0f)
            {
                return false;
            }

            return current == new Vector2(previous.x, 0f) ||
                   current == new Vector2(0f, previous.y);
        }

        private static float DirectionAngle(Vector2 direction)
        {
            return Mathf.Repeat(
                90f - Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg,
                360f
            );
        }

        // The slot closest to an angle other than the given one, is where the direction the wheel moves.
        private int NextNearestSlot(float angle, int skip)
        {
            float step = 360f / entries.Count;
            int best = skip;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < entries.Count; i++)
            {
                if (i == skip)
                {
                    continue;
                }

                float distance = Mathf.Abs(Mathf.DeltaAngle(angle, i * step));
                if (distance < bestDistance - 0.01f)
                {
                    best = i;
                    bestDistance = distance;
                }
            }

            return best;
        }

        private void ConfirmSelection()
        {
            if (!isOpen)
            {
                return;
            }

            ToolCrest selected = hasAimed &&
                                 selectedIndex >= 0 &&
                                 selectedIndex < entries.Count &&
                                 entries[selectedIndex].IsOwned
                ? entries[selectedIndex].Crest
                : null;

            // Let go to close, even on a locked slot
            CloseWheel();
            if (selected != null)
            {
                TryEquipCrest(selected);
            }
        }

        private void CloseWheel()
        {
            isOpen = false;
            isActivationPending = false;
            view?.Hide();
            NeutralizeHeroAxes(blockedHero);
            ReleaseInputBlocker();
            entries.Clear();
            hasAimed = false;
            openProgress = 0f;
            activationHeldTime = 0f;
            ClearActivationSource();
        }

        private void CancelPendingActivation()
        {
            isActivationPending = false;
            activationHeldTime = 0f;
            ClearActivationSource();
        }

        private void ClearActivationSource()
        {
            activationSource = ActivationSource.None;
            activationDevice = null;
            activationControl = null;
        }

        private float GetActivationHoldDuration()
        {
            return Mathf.Clamp(
                activationHoldDurationConfig?.Value ?? 0.25f,
                0f,
                5f
            );
        }

        private bool TryEquipCrest(ToolCrest requestedCrest)
        {
            if (requestedCrest == null || !CanRemainOpen())
            {
                return false;
            }

            // AP items and Cursed Crest traps can arrive while the wheel is open
            string requestedName = requestedCrest.name;
            BuildFixedCrestSlots();
            int validatedIndex = FindEntryIndex(requestedName);
            if (validatedIndex < 0 ||
                !entries[validatedIndex].IsOwned ||
                randomizer.IsSwitchBlocked())
            {
                return false;
            }

            ToolCrest crest = entries[validatedIndex].Crest;
            PlayerData playerData = PlayerData.instance;
            HeroController hero = HeroController.instance;
            if (crest == null || playerData == null || hero == null)
            {
                return false;
            }

            if (string.Equals(
                playerData.CurrentCrestID,
                crest.name,
                StringComparison.Ordinal))
            {
                return true;
            }

            string previousCrestId = playerData.CurrentCrestID;
            try
            {
                // The AP grant helper also resets controls, so use the normal crest switch
                ToolItemManager.SetEquippedCrest(crest.name);
                CrestSwitchHealth.ClearAfterSwitch(previousCrestId, playerData, hero, GameManager.SilentInstance);
                playerData.IsCurrentCrestTemp = false;
                ToolItemManager.RefreshEquippedState();
                ToolItemManager.SendEquippedChangedEvent(true);
                randomizer.AfterCrestEquipped();
                NeutralizeHeroAxes(hero);

                bool equipped = string.Equals(
                    playerData.CurrentCrestID,
                    crest.name,
                    StringComparison.Ordinal
                );

                if (equipped)
                {
                    Logger.LogDebug($"Equipped crest from wheel: {crest.name}");
                }
                else
                {
                    Logger.LogWarning($"Couldn't switch to crest '{crest.name}'");
                }

                return equipped;
            }
            catch (Exception ex)
            {
                Logger.LogError($"Could not equip crest '{crest.name}': {ex}");
                return false;
            }
        }

        private void BuildFixedCrestSlots()
        {
            entries.Clear();
            randomizer.RefreshSnapshot();

            List<ToolCrest> allCrests = ToolItemManager.GetAllCrests();
            if (allCrests == null)
            {
                return;
            }

            List<ToolCrest>[] candidates =
                new List<ToolCrest>[FixedCrestSlotNames.Length];
            for (int i = 0; i < candidates.Length; i++)
            {
                candidates[i] = new List<ToolCrest>();
            }

            foreach (ToolCrest crest in allCrests)
            {
                if (crest == null ||
                    string.IsNullOrEmpty(crest.name) ||
                    IsTemporarySpecialCrest(crest))
                {
                    continue;
                }

                int slotIndex = GetFixedCrestSlotIndex(crest.name);
                if (slotIndex >= 0)
                {
                    candidates[slotIndex].Add(crest);
                }
            }

            string currentCrestId = PlayerData.instance?.CurrentCrestID;
            for (int slotIndex = 0;
                 slotIndex < FixedCrestSlotNames.Length;
                 slotIndex++)
            {
                ToolCrest crest = ChooseCrestForFixedSlot(
                    candidates[slotIndex],
                    currentCrestId
                );
                entries.Add(new CrestEntry(
                    crest,
                    FixedCrestSlotNames[slotIndex],
                    slotIndex,
                    IsCrestSelectable(crest, currentCrestId)
                ));
            }
        }

        private ToolCrest ChooseCrestForFixedSlot(
            List<ToolCrest> candidates,
            string currentCrestId)
        {
            if (candidates == null || candidates.Count == 0)
            {
                return null;
            }

            ToolCrest selectable = null;
            ToolCrest baseVersion = null;
            ToolCrest visiblePreview = null;
            for (int i = 0; i < candidates.Count; i++)
            {
                ToolCrest crest = candidates[i];
                if (crest == null)
                {
                    continue;
                }

                if (string.Equals(
                    crest.name,
                    currentCrestId,
                    StringComparison.Ordinal))
                {
                    return crest;
                }

                if (IsCrestSelectable(crest, currentCrestId))
                {
                    // Use the latest unlocked Hunter upgrade
                    selectable = crest;
                }

                if (baseVersion == null && crest.IsBaseVersion)
                {
                    baseVersion = crest;
                }

                if (visiblePreview == null &&
                    crest.IsVisible &&
                    !crest.IsHidden)
                {
                    visiblePreview = crest;
                }
            }

            return selectable ?? baseVersion ?? visiblePreview ?? candidates[0];
        }

        private bool IsCrestSelectable(
            ToolCrest crest,
            string currentCrestId)
        {
            if (crest == null || crest.IsHidden || !crest.IsUnlocked)
            {
                return false;
            }

            bool isCurrent = string.Equals(
                crest.name,
                currentCrestId,
                StringComparison.Ordinal
            );
            return (crest.IsVisible || isCurrent) &&
                   randomizer.IsCrestOwned(crest);
        }

        private static bool IsTemporarySpecialCrest(ToolCrest crest)
        {
            if (crest == null)
            {
                return false;
            }

            try
            {
                if (ReferenceEquals(
                           crest,
                           GlobalSettings.Gameplay.CursedCrest
                       ) ||
                       ReferenceEquals(
                           crest,
                           GlobalSettings.Gameplay.CloaklessCrest
                       ))
                {
                    return true;
                }
            }
            catch
            {
                // Fall back to crest names if scene data isn't ready
            }

            string name = crest.name ?? string.Empty;
            return name.IndexOf(
                       "Cloakless",
                       StringComparison.OrdinalIgnoreCase
                   ) >= 0 ||
                   name.IndexOf(
                       "Cursed",
                       StringComparison.OrdinalIgnoreCase
                   ) >= 0;
        }

        private int FindEntryIndex(string crestName)
        {
            int fixedSlotIndex = GetFixedCrestSlotIndex(crestName);
            if (fixedSlotIndex < 0 || fixedSlotIndex >= entries.Count)
            {
                return -1;
            }

            return entries[fixedSlotIndex].FixedSlotIndex == fixedSlotIndex
                ? fixedSlotIndex
                : -1;
        }

        private static int GetFixedCrestSlotIndex(string crestName)
        {
            if (string.IsNullOrEmpty(crestName))
            {
                return -1;
            }

            if (crestName.StartsWith(
                "Hunter",
                StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            if (string.Equals(crestName, "Seafarer_v2", StringComparison.OrdinalIgnoreCase))
            {
                crestName = "Seafarer";
            }

            for (int i = 1; i < FixedCrestSlotNames.Length; i++)
            {
                if (string.Equals(
                    FixedCrestSlotNames[i],
                    crestName,
                    StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return -1;
        }

        private bool CanOpenNow()
        {
            return CanUseWheelRuntime() &&
                   HeroController.instance != null &&
                   !HeroController.instance.IsInputBlocked();
        }

        private bool CanRemainOpen()
        {
            return CanUseWheelRuntime() && !HasForeignInputBlocker();
        }

        private bool CanUseWheelRuntime()
        {
            try
            {
                GameManager gameManager = GameManager.SilentInstance;
                HeroController hero = HeroController.instance;
                PlayerData playerData = PlayerData.instance;

                return gameManager != null &&
                       gameManager.GameState == GameState.PLAYING &&
                       gameManager.IsGameplayScene() &&
                       hero != null &&
                       hero.CanTakeControl() &&
                       playerData != null &&
                       !playerData.IsCurrentCrestTemp &&
                       !playerData.IsAnyCursed &&
                       !ToolItemManager.IsCursed &&
                       !ToolItemManager.IsInCutscene &&
                       !ToolItemManager.IsChangingActiveState &&
                       !randomizer.IsSwitchBlocked();
            }
            catch
            {
                return false;
            }
        }

        private bool HasForeignInputBlocker()
        {
            HeroController hero = HeroController.instance;
            if (hero == null || InputBlockersField == null)
            {
                return false;
            }

            try
            {
                IEnumerable blockers =
                    InputBlockersField.GetValue(hero) as IEnumerable;
                if (blockers == null)
                {
                    return false;
                }

                foreach (object blocker in blockers)
                {
                    if (blocker is UnityEngine.Object unityBlocker &&
                        unityBlocker == null)
                    {
                        // Ignore destroyed blockers, like the game does
                        continue;
                    }

                    if (blocker != null &&
                        !ReferenceEquals(blocker, this))
                    {
                        return true;
                    }
                }
            }
            catch
            {
                // Fall back to the wheel's own input checks
            }

            return false;
        }

        private static HeroActions GetHeroActions()
        {
            try
            {
                GameManager gameManager = GameManager.SilentInstance;
                InputHandler inputHandler = gameManager?.inputHandler;
                return inputHandler == null || InputActionsField == null
                    ? null
                    : InputActionsField.GetValue(inputHandler) as HeroActions;
            }
            catch
            {
                return null;
            }
        }

        private bool WasActivationReleased()
        {
            if (activationSource == ActivationSource.Keyboard)
            {
                return keyboardActivationWasReleased;
            }
            if (activationSource != ActivationSource.Controller)
            {
                return false;
            }

            try
            {
                return activationControl != null &&
                       activationControl.WasReleased;
            }
            catch
            {
                return false;
            }
        }

        private bool IsActivationPressed()
        {
            if (activationSource == ActivationSource.Keyboard)
            {
                return keyboardActivationPressed;
            }
            if (activationSource != ActivationSource.Controller)
            {
                return false;
            }

            try
            {
                return activationControl != null &&
                       activationControl.IsPressed;
            }
            catch
            {
                return false;
            }
        }

        private static Vector3 GetHeroCenter(HeroController hero)
        {
            if (hero == null)
            {
                return Vector3.zero;
            }

            try
            {
                // Center on Hornet without letting the needle pull the wheel sideways
                Vector3 center = hero.Bounds.center;
                Renderer heroRenderer = HeroRendererField?.GetValue(hero)
                    as Renderer;
                if (heroRenderer != null && heroRenderer.bounds.size.y > 0f)
                {
                    center.y = heroRenderer.bounds.center.y;
                }
                return center;
            }
            catch
            {
                return hero.transform.position + Vector3.up;
            }
        }

        private static void NeutralizeHeroAxes(HeroController hero)
        {
            if (hero == null)
            {
                return;
            }

            try
            {
                hero.move_input = 0f;
                hero.vertical_input = 0f;
            }
            catch (Exception ex)
            {
                Log?.LogWarning($"Couldn't clear movement input after closing the wheel: {ex.Message}");
            }
        }

        private void ReleaseInputBlocker()
        {
            if (blockedHero == null)
            {
                return;
            }

            try
            {
                blockedHero.RemoveInputBlocker(this);
            }
            catch
            {
                // Scene changes can destroy the old hero
            }
            finally
            {
                blockedHero = null;
            }
        }
    }

    internal sealed class CrestEntry
    {
        internal CrestEntry(
            ToolCrest crest,
            string slotName,
            int fixedSlotIndex,
            bool isOwned)
        {
            Crest = crest;
            InternalName = crest?.name ?? slotName ?? string.Empty;
            SlotName = slotName ?? InternalName;
            FixedSlotIndex = fixedSlotIndex;
            IsOwned = isOwned;
        }

        internal ToolCrest Crest { get; }
        internal string InternalName { get; }
        internal string SlotName { get; }
        internal int FixedSlotIndex { get; }
        internal bool IsOwned { get; }

        internal Sprite Sprite
        {
            get
            {
                if (Crest == null)
                {
                    return null;
                }

                return Crest.CrestSilhouette != null
                    ? Crest.CrestSilhouette
                    : Crest.CrestSprite;
            }
        }
    }

}
