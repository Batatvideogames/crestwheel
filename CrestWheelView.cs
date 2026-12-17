using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CrestWheel
{
    internal sealed class CrestWheelView : IDisposable
    {
        private static readonly Color NormalIcon =
            new Color(0.58f, 0.56f, 0.52f, 0.92f);
        private static readonly Color EquippedIcon =
            new Color(0.80f, 0.74f, 0.60f, 1f);
        private static readonly Color SelectedIcon =
            new Color(0.95f, 0.87f, 0.76f, 1f);
        private static readonly Color LockedIcon =
            new Color(0.36f, 0.37f, 0.39f, 0.46f);
        private static readonly Color LockedHoveredIcon =
            new Color(0.46f, 0.47f, 0.49f, 0.68f);

        private readonly List<GameObject> iconRoots = new List<GameObject>();
        private readonly List<Image> iconImages = new List<Image>();
        private readonly List<CrestEntry> entries = new List<CrestEntry>();

        private GameObject canvasObject;
        private GameObject wheelObject;
        private RectTransform canvasRect;
        private RectTransform wheelRect;
        private CanvasGroup canvasGroup;
        private Image dimImage;
        private RadialRingGraphic ringGraphic;
        private float configuredScale = 1f;

        internal void Show(
            IReadOnlyList<CrestEntry> sourceEntries,
            int equippedIndex,
            int selectedIndex,
            bool hasAimed,
            float scale,
            float dimAmount)
        {
            EnsureCanvas();
            entries.Clear();
            for (int i = 0; i < sourceEntries.Count; i++)
            {
                entries.Add(sourceEntries[i]);
            }

            configuredScale = Mathf.Clamp(scale, 0.65f, 1.50f);
            dimImage.color = new Color(
                0.008f,
                0.006f,
                0.012f,
                Mathf.Clamp(dimAmount, 0f, 0.8f)
            );

            BuildIcons();
            ringGraphic.Configure(
                entries,
                selectedIndex,
                equippedIndex,
                hasAimed
            );
            SetSelection(selectedIndex, equippedIndex, hasAimed);
            canvasGroup.alpha = 0f;
            wheelObject.transform.localScale = Vector3.one * configuredScale * 0.94f;
            canvasObject.SetActive(true);
        }

        internal void SetWorldCenter(Vector3 worldCenter)
        {
            if (canvasObject == null ||
                !canvasObject.activeSelf ||
                canvasRect == null ||
                wheelRect == null)
            {
                return;
            }

            GameCameras gameCameras = GameCameras.SilentInstance;
            Camera worldCamera = gameCameras?.mainCamera ?? Camera.main;
            if (worldCamera == null)
            {
                return;
            }

            Vector3 screenPoint = worldCamera.WorldToScreenPoint(worldCenter);
            if (screenPoint.z <= 0f)
            {
                return;
            }

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    canvasRect,
                    screenPoint,
                    null,
                    out Vector2 localPoint))
            {
                wheelRect.anchoredPosition = localPoint;
            }
        }

        internal void SetSelection(
            int selectedIndex,
            int equippedIndex,
            bool hasAimed)
        {
            if (entries.Count == 0 ||
                selectedIndex < 0 ||
                selectedIndex >= entries.Count)
            {
                return;
            }

            ringGraphic.Configure(
                entries,
                selectedIndex,
                equippedIndex,
                hasAimed
            );

            for (int i = 0; i < iconRoots.Count; i++)
            {
                bool selected = hasAimed && i == selectedIndex;
                bool equipped = i == equippedIndex;
                bool owned = entries[i].IsOwned;

                iconRoots[i].transform.localScale = Vector3.one *
                    (selected ? (owned ? 1.08f : 1.03f) : 1f);
                iconImages[i].enabled = iconImages[i].sprite != null;
                iconImages[i].color = !owned
                    ? selected
                        ? LockedHoveredIcon
                        : LockedIcon
                    : selected
                        ? SelectedIcon
                        : equipped
                            ? EquippedIcon
                            : NormalIcon;
            }

        }

        internal void SetOpenProgress(float progress)
        {
            if (canvasObject == null || !canvasObject.activeSelf)
            {
                return;
            }

            float eased = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(progress));
            canvasGroup.alpha = eased;
            wheelObject.transform.localScale = Vector3.one *
                configuredScale * Mathf.Lerp(0.94f, 1f, eased);
        }

        internal void Hide()
        {
            if (canvasObject != null)
            {
                canvasObject.SetActive(false);
            }
        }

        public void Dispose()
        {
            if (canvasObject != null)
            {
                UnityEngine.Object.Destroy(canvasObject);
                canvasObject = null;
            }

        }

        private void EnsureCanvas()
        {
            if (canvasObject != null)
            {
                return;
            }
            canvasObject = new GameObject(
                "CrestWheel.Canvas",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(CanvasScaler),
                typeof(CanvasGroup)
            );
            UnityEngine.Object.DontDestroyOnLoad(canvasObject);
            canvasRect = canvasObject.GetComponent<RectTransform>();

            Canvas canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;

            CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            canvasGroup = canvasObject.GetComponent<CanvasGroup>();
            canvasGroup.interactable = false;
            canvasGroup.blocksRaycasts = false;

            dimImage = CreateImage("Dim", canvasObject.transform, null);
            StretchToParent(dimImage.rectTransform);

            wheelObject = new GameObject("Wheel", typeof(RectTransform));
            wheelRect = wheelObject.GetComponent<RectTransform>();
            wheelRect.SetParent(canvasObject.transform, false);
            wheelRect.anchorMin = new Vector2(0.5f, 0.5f);
            wheelRect.anchorMax = new Vector2(0.5f, 0.5f);
            wheelRect.pivot = new Vector2(0.5f, 0.5f);
            wheelRect.sizeDelta = new Vector2(480f, 480f);
            wheelRect.anchoredPosition = Vector2.zero;

            GameObject ringObject = new GameObject(
                "Segments",
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(RadialRingGraphic)
            );
            RectTransform ringRect = ringObject.GetComponent<RectTransform>();
            ringRect.SetParent(wheelRect, false);
            ringRect.anchorMin = new Vector2(0.5f, 0.5f);
            ringRect.anchorMax = new Vector2(0.5f, 0.5f);
            ringRect.pivot = new Vector2(0.5f, 0.5f);
            ringRect.sizeDelta = new Vector2(440f, 440f);
            ringRect.anchoredPosition = Vector2.zero;
            ringGraphic = ringObject.GetComponent<RadialRingGraphic>();
            ringGraphic.raycastTarget = false;

            canvasObject.SetActive(false);
        }

        private void BuildIcons()
        {
            for (int i = 0; i < iconRoots.Count; i++)
            {
                if (iconRoots[i] != null)
                {
                    iconRoots[i].SetActive(false);
                    UnityEngine.Object.Destroy(iconRoots[i]);
                }
            }

            iconRoots.Clear();
            iconImages.Clear();

            int count = entries.Count;
            if (count == 0)
            {
                return;
            }

            float radius = 176f;
            float circumferencePerIcon = 2f * Mathf.PI * radius / count;
            float iconSize = Mathf.Clamp(
                circumferencePerIcon * 0.34f,
                42f,
                60f
            );
            RectTransform parent = wheelObject.GetComponent<RectTransform>();

            for (int i = 0; i < count; i++)
            {
                float angle = (90f - i * (360f / count)) * Mathf.Deg2Rad;
                Vector2 position = new Vector2(
                    Mathf.Cos(angle) * radius,
                    Mathf.Sin(angle) * radius
                );

                GameObject root = new GameObject(
                    "Crest " + entries[i].InternalName,
                    typeof(RectTransform)
                );
                RectTransform rootRect = root.GetComponent<RectTransform>();
                rootRect.SetParent(parent, false);
                rootRect.anchorMin = new Vector2(0.5f, 0.5f);
                rootRect.anchorMax = new Vector2(0.5f, 0.5f);
                rootRect.pivot = new Vector2(0.5f, 0.5f);
                rootRect.sizeDelta = new Vector2(iconSize + 8f, iconSize + 8f);
                rootRect.anchoredPosition = position;

                Image icon = CreateImage(
                    "Icon",
                    rootRect,
                    entries[i].Sprite
                );
                SetCenteredRect(
                    icon.rectTransform,
                    iconSize,
                    iconSize,
                    Vector2.zero
                );
                icon.preserveAspect = true;
                icon.useSpriteMesh = true;
                icon.enabled = icon.sprite != null;

                iconRoots.Add(root);
                iconImages.Add(icon);
            }
        }

        private static Image CreateImage(
            string name,
            Transform parent,
            Sprite sprite)
        {
            GameObject imageObject = new GameObject(
                name,
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(Image)
            );
            RectTransform rect = imageObject.GetComponent<RectTransform>();
            rect.SetParent(parent, false);

            Image image = imageObject.GetComponent<Image>();
            image.sprite = sprite;
            image.raycastTarget = false;
            return image;
        }

        private static void StretchToParent(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private static void SetCenteredRect(
            RectTransform rect,
            float width,
            float height,
            Vector2 position)
        {
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = position;
        }

    }

    public sealed class RadialRingGraphic : MaskableGraphic
    {
        private int segmentCount;
        private int selectedIndex;
        private int equippedIndex;
        private bool hasSelection;
        private bool[] ownedSlots = Array.Empty<bool>();

        internal void Configure(
            IReadOnlyList<CrestEntry> entries,
            int selected,
            int equipped,
            bool selectionActive)
        {
            segmentCount = entries?.Count ?? 0;
            selectedIndex = selected;
            equippedIndex = equipped;
            hasSelection = selectionActive;

            if (ownedSlots.Length != segmentCount)
            {
                ownedSlots = new bool[segmentCount];
            }

            for (int i = 0; i < segmentCount; i++)
            {
                ownedSlots[i] = entries[i].IsOwned;
            }
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vertexHelper)
        {
            vertexHelper.Clear();
            if (segmentCount <= 0)
            {
                return;
            }

            Rect rect = GetPixelAdjustedRect();
            Vector2 center = rect.center;
            float outerRadius = Mathf.Min(rect.width, rect.height) * 0.47f;
            float innerRadius = outerRadius - 62f;
            float span = 360f / segmentCount;
            float gap = Mathf.Min(1.25f, span * 0.035f);
            int curveSteps = Mathf.Clamp(Mathf.CeilToInt(span / 3.5f), 8, 64);

            for (int segment = 0; segment < segmentCount; segment++)
            {
                bool owned = segment < ownedSlots.Length && ownedSlots[segment];
                bool selected = hasSelection && segment == selectedIndex;
                bool equipped = segment == equippedIndex;
                Color32 segmentColor = !owned
                    ? selected
                        ? new Color(0.065f, 0.065f, 0.075f, 0.62f)
                        : new Color(0.018f, 0.018f, 0.023f, 0.46f)
                    : selected
                        ? new Color(0.25f, 0.055f, 0.075f, 0.90f)
                        : new Color(0.035f, 0.032f, 0.040f, 0.80f);

                float middle = 90f - segment * span;
                float start = middle - span * 0.5f + gap * 0.5f;
                float end = middle + span * 0.5f - gap * 0.5f;
                AddArcStrip(
                    vertexHelper,
                    center,
                    innerRadius,
                    outerRadius,
                    start,
                    end,
                    curveSteps,
                    segmentColor
                );

                if (equipped && owned)
                {
                    float markerSpan = Mathf.Min(22f, span * 0.28f);
                    int markerSteps = Mathf.Clamp(
                        Mathf.CeilToInt(markerSpan / 2.5f),
                        4,
                        12
                    );
                    AddArcStrip(
                        vertexHelper,
                        center,
                        innerRadius + 3f,
                        innerRadius + 7f,
                        middle - markerSpan * 0.5f,
                        middle + markerSpan * 0.5f,
                        markerSteps,
                        new Color(0.76f, 0.68f, 0.52f, 0.92f)
                    );
                }
            }
        }

        private static void AddArcStrip(
            VertexHelper vertexHelper,
            Vector2 center,
            float innerRadius,
            float outerRadius,
            float startDegrees,
            float endDegrees,
            int curveSteps,
            Color32 color)
        {
            int firstVertex = vertexHelper.currentVertCount;
            for (int step = 0; step <= curveSteps; step++)
            {
                float angle = Mathf.Lerp(
                    startDegrees,
                    endDegrees,
                    step / (float)curveSteps
                ) * Mathf.Deg2Rad;
                Vector2 direction = new Vector2(
                    Mathf.Cos(angle),
                    Mathf.Sin(angle)
                );

                UIVertex inner = UIVertex.simpleVert;
                inner.color = color;
                inner.position = center + direction * innerRadius;
                vertexHelper.AddVert(inner);

                UIVertex outer = UIVertex.simpleVert;
                outer.color = color;
                outer.position = center + direction * outerRadius;
                vertexHelper.AddVert(outer);
            }

            for (int step = 0; step < curveSteps; step++)
            {
                int a = firstVertex + step * 2;
                int b = a + 1;
                int c = a + 2;
                int d = a + 3;
                vertexHelper.AddTriangle(a, b, d);
                vertexHelper.AddTriangle(a, d, c);
            }
        }
    }
}
