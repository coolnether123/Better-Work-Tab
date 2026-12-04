// Copyright Karel Kroeze, 2018-2021.
// ColourPicker/ColourPicker/Dialog_ColourPicker.cs

using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using UnityEngine;
using Verse;
using Object = UnityEngine.Object;

namespace Spine.UI.ColourPicker {
    public class Dialog_ColourPicker : Window {
        private static Action<string> _defaultDebugLogger;

        private controls _activeControl = controls.none;

        private Color _alphaBGColorA = Color.white,
                      _alphaBGColorB = new Color(.85f, .85f, .85f);

        private readonly Action<Color, bool> _callback;
        private readonly Action<Color> _previewCallback;
        private readonly Action<string> _debugLogger;

        private Texture2D _colourPickerBG,
                          _huePickerBG,
                          _alphaPickerBG,
                          _tempPreviewBG,
                          _previewBG,
                          _pickerAlphaBG,
                          _sliderAlphaBG,
                          _previewAlphaBG;

        private string _hex;

        private Vector2? _initialPosition;
        private readonly float _margin = 6f;
        private readonly float _buttonHeight = 30f;
        private readonly float _fieldHeight = 24f;
        private float _huePosition;
        private float _alphaPosition;
        private float _unitsPerPixel;
        private float _h;
        private float _s;
        private float _v;
        private readonly int _pickerSize = 300,
                    _sliderWidth = 15,
                    _alphaBGBlockSize = 10,
                    _previewSize =
                        90, // odd multiple of alphaBGblocksize forces alternation of the background texture grid.
                    _handleSize = 10,
                    _recentSize = 20;

        private Vector2 _position = Vector2.zero;

        private readonly RecentColours _recentColours = new RecentColours();


        // used in the picker only
        private Color _tempColour;

        public bool autoApply = false;
        public Action onCancel;
        public Action onPostClose;


        // the colour getting passed out if requested
        public Color curColour;
        private readonly TextField<string> HexField;
        public bool minimalistic = false;

        // Properties to signal the container window
        //public bool WantsToClose { get; private set; }
        //public bool Accepted { get; private set; }

        private readonly TextField<float> RedField,
                                 GreenField,
                                 BlueField,
                                 HueField,
                                 SaturationField,
                                 ValueField,
                                 Alpha1Field,
                                 Alpha2Field;

        private readonly List<string> textFieldIds;

        /// <summary>
        ///     Call with the current colour, and a callback which will be passed the new colour when 'OK' or 'Apply' is pressed. The bool in the callback is true when 'OK' is pressed.
        ///     Optionally, the colour pickers' position can be provided.
        /// </summary>
        /// <param name="color">The current colour</param>
        /// <param name="callback">Callback to be invoked with the selected colour when 'OK' or 'Apply' are pressed. Color is the selected color. Bool is true when OK is pressed.</param>
        /// <param name="position">Top left position of the colour picker (defaults to screen center)</param>
        public Dialog_ColourPicker(
            Color color,
            Action<Color, bool> callback = null,
            Vector2? position = null,
            Action<string> debugLogger = null,
            Action<Color> previewCallback = null) {
            absorbInputAroundWindow = true;
            closeOnClickedOutside = true;

            _callback = callback;
            _previewCallback = previewCallback;
            _debugLogger = debugLogger ?? _defaultDebugLogger;
            _initialPosition = position;

            curColour = color;
            tempColour = color;

            HueField = TextField<float>.Float01(H, "Hue", h => H = h);
            SaturationField = TextField<float>.Float01(S, "Saturation", s => S = s);
            ValueField = TextField<float>.Float01(V, "Value", v => V = v);
            Alpha1Field = TextField<float>.Float01(A, "Alpha1", a => A = a);
            RedField = TextField<float>.Float01(color.r, "Red", r => R = r);
            GreenField = TextField<float>.Float01(color.g, "Green", g => G = g);
            BlueField = TextField<float>.Float01(color.b, "Blue", b => B = b);
            Alpha2Field = TextField<float>.Float01(A, "Alpha2", a => A = a);
            HexField = TextField<string>.Hex(Hex, "Hex", hex => Hex = hex);

            textFieldIds = new List<string>(new[]
            {
                "Hue", "Saturation", "Value", "Alpha1", "Red", "Green", "Blue", "Alpha2", "Hex"
            });

            NotifyRGBUpdated();
        }

        public static void ConfigureDebugLogger(Action<string> debugLogger)
        {
            _defaultDebugLogger = debugLogger;
        }

        public float A {
            get => tempColour.a;
            set {
                Color color = tempColour;
                color.a = Mathf.Clamp(value, 0f, 1f);
                tempColour = color;
                NotifyRGBUpdated();
            }
        }

        public Texture2D AlphaPickerBG {
            get {
                if (_alphaPickerBG == null) {
                    CreateAlphaPickerBG();
                }

                return _alphaPickerBG;
            }
        }

        public float B {
            get => tempColour.b;
            set {
                Color color = tempColour;
                color.b = Mathf.Clamp(value, 0f, 1f);
                tempColour = color;
                NotifyRGBUpdated();
            }
        }

        public Texture2D ColourPickerBG {
            get {
                if (_colourPickerBG == null) {
                    CreateColourPickerBG();
                }

                return _colourPickerBG;
            }
        }

        public float G {
            get => tempColour.g;
            set {
                Color color = tempColour;
                color.g = Mathf.Clamp(value, 0f, 1f);
                tempColour = color;
                NotifyRGBUpdated();
            }
        }

        public float H {
            get => _h;
            set {
                _h = Mathf.Clamp(value, 0f, 1f);
                NotifyHSVUpdated();
                CreateColourPickerBG();
                CreateAlphaPickerBG();
            }
        }

        public string Hex {
            get => $"#{ColorUtility.ToHtmlStringRGBA(tempColour)}";
            set {
                _hex = value;
                NotifyHexUpdated();
            }
        }

        public Texture2D HuePickerBG {
            get {
                if (_huePickerBG == null) {
                    CreateHuePickerBG();
                }

                return _huePickerBG;
            }
        }

#if RWT_HAS_COLOR_PICKER_WINDOW_LAYOUT
        public Vector2 InitialPosition => _initialPosition ??
                                          new Vector2(Verse.UI.screenWidth - InitialSize.x,
                                                      Verse.UI.screenHeight - InitialSize.y) / 2f;

        public override Vector2 InitialSize
        {
            get
            {
                float recentWidth = _previewSize * 2f;
                int cols = Mathf.Max(1, Mathf.FloorToInt(recentWidth / _recentSize));

                // Calculate FULL recent colors height (pinned + unpinned)
                float recentHeight = GetRecentSectionHeight(recentWidth);

                // Calculate the total height required by the right-hand column content
                float rightColumnHeight = _previewSize          // New/Old color preview
                                        + _margin               // Gap
                                        + recentHeight          // Recent colors (full height)
                                        + _margin               // Gap
                                        + (_fieldHeight * 3)    // HSV, RGB, HEX fields
                                        + (_margin * 2)         // Gaps between fields
                                        + _margin               // Gap
                                        + (_buttonHeight * 2)   // Apply/Cancel and OK buttons
                                        + _margin;              // Gap between button rows

                // The window height should be the larger of the two columns (picker vs right-side content)
                float contentHeight = Mathf.Max(_pickerSize, rightColumnHeight);

                // The full window size includes standard margins around the content
                return new Vector2(
                    _pickerSize + (3 * _margin) + (2 * _sliderWidth) + (2 * _previewSize) + (StandardMargin * 2),
                    contentHeight + (StandardMargin * 2));
            }
        }
        public Texture2D PickerAlphaBG {
            get {
                if (_pickerAlphaBG == null) {
                    CreateAlphaBG(ref _pickerAlphaBG, _pickerSize, _pickerSize);
                }

                return _pickerAlphaBG;
            }
        }

        public Texture2D PreviewAlphaBG {
            get {
                if (_previewAlphaBG == null) {
                    CreateAlphaBG(ref _previewAlphaBG, _previewSize, _previewSize);
                }

                return _previewAlphaBG;
            }
        }

        public Texture2D PreviewBG {
            get {
                if (_previewBG == null) {
                    CreatePreviewBG(ref _previewBG, curColour);
                }

                return _previewBG;
            }
        }

        public float R {
            get => tempColour.r;
            set {
                Color color = tempColour;
                color.r = Mathf.Clamp(value, 0f, 1f);
                tempColour = color;
                NotifyRGBUpdated();
            }
        }

        public float S {
            get => _s;
            set {
                _s = Mathf.Clamp(value, 0f, 1f);
                NotifyHSVUpdated();
                CreateAlphaPickerBG();
            }
        }


        public Texture2D SliderAlphaBG {
            get {
                if (_sliderAlphaBG == null) {
                    CreateAlphaBG(ref _sliderAlphaBG, _sliderWidth, _pickerSize);
                }

                return _sliderAlphaBG;
            }
        }

        public Color tempColour {
            get => _tempColour;
            set {
                _tempColour = value;
                _previewCallback?.Invoke(value);
                if (autoApply || minimalistic) {
                    SetColor(false);
                }
            }
        }

        public Texture2D TempPreviewBG {
            get {
                if (_tempPreviewBG == null) {
                    CreatePreviewBG(ref _tempPreviewBG, tempColour);
                }

                return _tempPreviewBG;
            }
        }

        public float UnitsPerPixel {
            get {
                if (_unitsPerPixel == 0.0f) {
                    _unitsPerPixel = 1f / _pickerSize;
                }

                return _unitsPerPixel;
            }
        }

        public float V {
            get => _v;
            set {
                _v = Mathf.Clamp(value, 0f, 1f);
                NotifyHSVUpdated();
                CreateAlphaPickerBG();
            }
        }

        public void AlphaAction(float pos) {
            float alpha = Mathf.Clamp01(1f - UnitsPerPixel * pos);
            _alphaPosition = pos;
            if (alpha != A) A = alpha;
        }

        private void CreateAlphaBG(ref Texture2D bg, int width, int height) {
            Texture2D tex = new Texture2D(width, height);

            // initialize color arrays for blocks
            Color[] bgA = new Color[_alphaBGBlockSize * _alphaBGBlockSize];
            for (int i = 0; i < bgA.Length; i++) {
                bgA[i] = _alphaBGColorA;
            }

            Color[] bgB = new Color[_alphaBGBlockSize * _alphaBGBlockSize];
            for (int i = 0; i < bgB.Length; i++) {
                bgB[i] = _alphaBGColorB;
            }

            // set blocks of pixels at a time
            // this also sets border blocks, meaning it'll try to set out of bounds pixels.
            int row = 0;
            for (int x = 0; x < width; x += _alphaBGBlockSize) {
                int column = row;
                for (int y = 0; y < height; y += _alphaBGBlockSize) {
                    int blockWidth = Mathf.Min(_alphaBGBlockSize, width - x);
                    int blockHeight = Mathf.Min(_alphaBGBlockSize, height - y);
                    tex.SetPixels(x, y, blockWidth, blockHeight, column % 2 == 0 ? bgA : bgB);
                        column++;
                }

                row++;
            }

            tex.Apply();
            SwapTexture(ref bg, tex);
        }

        private void CreateAlphaPickerBG() {
            Texture2D tex = new Texture2D(1, _pickerSize);

            int h = _pickerSize;
            float hu = 1f / h;

            // RGB color from cache, alternate a
            for (int y = 0; y < h; y++) {
                tex.SetPixel(0, y, new Color(tempColour.r, tempColour.g, tempColour.b, y * hu));
            }

            tex.Apply();

            SwapTexture(ref _alphaPickerBG, tex);
        }

        private void CreateColourPickerBG() {
            float S, V;
            int w = _pickerSize;
            int h = _pickerSize;
            float wu = UnitsPerPixel;
            float hu = UnitsPerPixel;

            Texture2D tex = new Texture2D(w, h);

            // HSV colours, H in slider, S horizontal, V vertical.
            for (int x = 0; x < w; x++) {
                for (int y = 0; y < h; y++) {
                    S = x * wu;
                    V = y * hu;
                    tex.SetPixel(x, y, HSVAToRGB(H, S, V, A));
                }
            }

            tex.Apply();

            SwapTexture(ref _colourPickerBG, tex);
        }

        private void CreateHuePickerBG() {
            Texture2D tex = new Texture2D(1, _pickerSize);

            int h = _pickerSize;
            float hu = 1f / h;

            // HSV colours, S = V = 1
            for (int y = 0; y < h; y++) {
                tex.SetPixel(0, y, Color.HSVToRGB(hu * y, 1f, 1f, true));
            }

            tex.Apply();

            SwapTexture(ref _huePickerBG, tex);
        }

        public void CreatePreviewBG(ref Texture2D bg, Color col) {
            SwapTexture(ref bg, SolidColorMaterials.NewSolidColorTexture(col));
        }

        [Conditional("DEBUG")]
        private void Debug(string msg) {
            if (Traverse.Create(typeof(Log)).Field("reachedMaxMessagesLimit").GetValue<bool>()) {
#if RWT_HAS_COLOR_PICKER_ACCEPT_CANCEL
                Log.ResetMessageCount();
#endif
            }

            _debugLogger?.Invoke($"ColourPicker :: {msg}");
        }

        public override void DoWindowContents(Rect inRect)
        {
            // set up rects
            Rect pickerRect = new Rect(inRect.xMin, inRect.yMin, _pickerSize, _pickerSize);
            Rect hueRect = new Rect(pickerRect.xMax + _margin, inRect.yMin, _sliderWidth, _pickerSize);
            Rect alphaRect = new Rect(hueRect.xMax + _margin, inRect.yMin, _sliderWidth, _pickerSize);
            Rect previewRect = new Rect(alphaRect.xMax + _margin, inRect.yMin, _previewSize, _previewSize);
            Rect previewOldRect = new Rect(previewRect.xMax, inRect.yMin, _previewSize, _previewSize);
            Rect recentRect = new Rect(previewRect.xMin, previewRect.yMax + _margin, _previewSize * 2,
                          _recentSize * 2);
            recentRect.height = Mathf.Max(recentRect.height, GetRecentSectionHeight(recentRect.width));

            Rect hsvFieldRect = new Rect(alphaRect.xMax + _margin,
                                        recentRect.yMax + _margin,
                                        _previewSize * 2, _fieldHeight);

            Rect rgbFieldRect = new Rect(hsvFieldRect.x,
                                        hsvFieldRect.yMax + _margin,
                                        _previewSize * 2, _fieldHeight);

            Rect hexRect = new Rect(rgbFieldRect.x,
                                   rgbFieldRect.yMax + _margin,
                                   _previewSize * 2, _fieldHeight);

            Rect setRect = new Rect(hexRect.x,
                                   hexRect.yMax + _margin,
                                   _previewSize - (_margin / 2), _buttonHeight);

            Rect cancelRect = new Rect(setRect.xMax + _margin,
                                      setRect.y,
                                      _previewSize - (_margin / 2), _buttonHeight);

            Rect doneRect = new Rect(setRect.x,
                                    setRect.yMax + _margin,
                                    _previewSize * 2, _buttonHeight);

            // draw transparency backgrounds
            GUI.DrawTexture(pickerRect, PickerAlphaBG);
            GUI.DrawTexture(alphaRect, SliderAlphaBG);
            GUI.DrawTexture(previewRect, PreviewAlphaBG);
            GUI.DrawTexture(previewOldRect, PreviewAlphaBG);

            // draw picker foregrounds
            GUI.DrawTexture(pickerRect, ColourPickerBG);
            GUI.DrawTexture(hueRect, HuePickerBG);
            GUI.DrawTexture(alphaRect, AlphaPickerBG);
            GUI.DrawTexture(previewRect, TempPreviewBG);
            GUI.DrawTexture(previewOldRect, PreviewBG);

            if (Widgets.ButtonInvisible(previewOldRect))
            {
                tempColour = curColour;
                NotifyRGBUpdated();
            }

            // draw recent colours
            DrawRecent(recentRect);

            // draw slider handles
            // TODO: get HSV from RGB for init of handles.
            Rect hueHandleRect = new Rect(hueRect.xMin - 3f, hueRect.yMin + _huePosition - (_handleSize / 2),
                                         _sliderWidth + 6f, _handleSize);
            Rect alphaHandleRect = new Rect(alphaRect.xMin - 3f, alphaRect.yMin + _alphaPosition - (_handleSize / 2),
                                           _sliderWidth + 6f, _handleSize);
            Rect pickerHandleRect = new Rect(pickerRect.xMin + _position.x - (_handleSize / 2),
                                            pickerRect.yMin + _position.y - (_handleSize / 2), _handleSize, _handleSize);
            GUI.DrawTexture(hueHandleRect, TempPreviewBG);
            GUI.DrawTexture(alphaHandleRect, TempPreviewBG);
            GUI.DrawTexture(pickerHandleRect, TempPreviewBG);

            GUI.color = Color.gray;
            Widgets.DrawBox(hueHandleRect);
            Widgets.DrawBox(alphaHandleRect);
            Widgets.DrawBox(pickerHandleRect);
            GUI.color = Color.white;

            // reset active control on mouseup
            if (Input.GetMouseButtonUp(0))
            {
                _activeControl = controls.none;
            }

            DrawColourPicker(pickerRect);
            DrawHuePicker(hueRect);
            DrawAlphaPicker(alphaRect);
            DrawFields(hsvFieldRect, rgbFieldRect, hexRect);
            DrawButtons(doneRect, setRect, cancelRect);

            GUI.color = Color.white;
        }

        private void DrawAlphaPicker(Rect alphaRect)
        {
            // alpha picker interaction
            if (Mouse.IsOver(alphaRect))
            {
                if (Input.GetMouseButtonDown(0))
                {
                    _activeControl = controls.alphaPicker;
                }

                if (Event.current.type == EventType.ScrollWheel)
                {
                    A -= Event.current.delta.y * UnitsPerPixel;
                    _alphaPosition = Mathf.Clamp(_alphaPosition + Event.current.delta.y, 0f, _pickerSize);
                    Event.current.Use();
                }

                if (_activeControl == controls.alphaPicker)
                {
                    float MousePosition = Event.current.mousePosition.y;
                    float PositionInRect = MousePosition - alphaRect.yMin;

                    AlphaAction(PositionInRect);
                }
            }
        }

        private void DrawButtons(Rect doneRect, Rect setRect, Rect cancelRect)
        {
            if (Widgets.ButtonText(doneRect, "OK"))
            {
                SetColor(true);
                Close();
                //Accepted = true;
                //WantsToClose = true;
            }

            if (Widgets.ButtonText(setRect, "Apply"))
            {
                SetColor(false);
            }

            if (Widgets.ButtonText(cancelRect, "Cancel"))
            {
                onCancel?.Invoke();
                Close();
                //Accepted = false;
                //WantsToClose = true;
            }
        }

        private void DrawColourPicker(Rect pickerRect)
        {
            // colourpicker interaction
            if (Mouse.IsOver(pickerRect))
            {
                if (Input.GetMouseButtonDown(0))
                {
                    _activeControl = controls.colourPicker;
                }

                if (_activeControl == controls.colourPicker)
                {
                    Vector2 MousePosition = Event.current.mousePosition;
                    Vector2 PositionInRect = MousePosition - new Vector2(pickerRect.xMin, pickerRect.yMin);

                    PickerAction(PositionInRect);
                }
            }
        }

        private void DrawFields(Rect hsvFieldRect, Rect rgbFieldRect, Rect hexRect)
        {
            GameFont previousFont = Text.Font;
            TextAnchor previousAnchor = Text.Anchor;
            Color previousColor = GUI.color;
            try
            {
                Text.Font = GameFont.Small;

                Rect fieldRect = hsvFieldRect;
                fieldRect.width /= 5f;
                Text.Font = GameFont.Tiny;
                Text.Anchor = TextAnchor.MiddleCenter;
                GUI.color = Color.grey;
                Widgets.Label(fieldRect, "HSV");
                Text.Font = GameFont.Small;
                GUI.color = Color.white;
                fieldRect.x += fieldRect.width;
                HueField.Draw(fieldRect);
                fieldRect.x += fieldRect.width;
                SaturationField.Draw(fieldRect);
                fieldRect.x += fieldRect.width;
                ValueField.Draw(fieldRect);
                fieldRect.x += fieldRect.width;
                Alpha1Field.Draw(fieldRect);

                fieldRect = rgbFieldRect;
                fieldRect.width /= 5f;
                Text.Font = GameFont.Tiny;
                GUI.color = Color.grey;
                Widgets.Label(fieldRect, "RGB");
                Text.Font = GameFont.Small;
                GUI.color = Color.white;
                fieldRect.x += fieldRect.width;
                RedField.Draw(fieldRect);
                fieldRect.x += fieldRect.width;
                GreenField.Draw(fieldRect);
                fieldRect.x += fieldRect.width;
                BlueField.Draw(fieldRect);
                fieldRect.x += fieldRect.width;
                Alpha2Field.Draw(fieldRect);

                Text.Font = GameFont.Tiny;
                GUI.color = Color.grey;
                Widgets.Label(new Rect(hexRect.xMin, hexRect.yMin, fieldRect.width, hexRect.height), "HEX");
                Text.Font = GameFont.Small;
                GUI.color = Color.white;
                hexRect.xMin += fieldRect.width;
                HexField.Draw(hexRect);

                if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Tab)
                {
                    string curControl = GUI.GetNameOfFocusedControl();
                    int curControlIndex = textFieldIds.IndexOf(curControl);
                    GUI.FocusControl(textFieldIds[
                                         GenMath.PositiveMod(curControlIndex + (Event.current.shift ? -1 : 1),
                                                             textFieldIds.Count)]);
                }
            }
            finally
            {
                Text.Font = previousFont;
                Text.Anchor = previousAnchor;
                GUI.color = previousColor;
            }
        }

        private void DrawHuePicker(Rect hueRect)
        {
            // hue picker interaction
            if (Mouse.IsOver(hueRect))
            {
                if (Input.GetMouseButtonDown(0))
                {
                    _activeControl = controls.huePicker;
                }

                if (Event.current.type == EventType.ScrollWheel)
                {
                    H -= Event.current.delta.y * UnitsPerPixel;
                    _huePosition = Mathf.Clamp(_huePosition + Event.current.delta.y, 0f, _pickerSize);
                    Event.current.Use();
                }

                if (_activeControl == controls.huePicker)
                {
                    float MousePosition = Event.current.mousePosition.y;
                    float PositionInRect = MousePosition - hueRect.yMin;

                    HueAction(PositionInRect);
                }
            }
        }

        private float GetRecentSectionHeight(float width)
        {
            int cols = Mathf.Max(1, (int)(width / _recentSize));
            int pinnedRows = Mathf.CeilToInt(_recentColours.PinnedCount / (float)cols);
            int recentRows = Mathf.CeilToInt(_recentColours.Count / (float)cols);
            float totalRows = pinnedRows + recentRows;
            if (totalRows <= 0f)
            {
                return 0f;  // No minimum height when empty
            }

            float gap = pinnedRows > 0 && recentRows > 0 ? 4f : 0f;
            return totalRows * _recentSize + gap;
        }

        private void DrawRecent(Rect canvas)
        {
            int cols = Mathf.Max(1, (int)(canvas.width / _recentSize));
            GUI.BeginGroup(canvas);
            try
            {
                float yOffset = 0f;

                // Make copies to avoid modification during iteration
                var pinnedCopy = new List<Color>(_recentColours.PinnedColors);
                var recentCopy = new List<Color>();
                for (int i = 0; i < _recentColours.Count; i++)
                {
                    recentCopy.Add(_recentColours[i]);
                }

                if (pinnedCopy.Count > 0)
                {
                    DrawColourSection(pinnedCopy.Count, i => pinnedCopy[i], cols, ref yOffset, true);
                    if (recentCopy.Count > 0)
                    {
                        yOffset += 4f;
                    }
                }

                if (recentCopy.Count > 0)
                {
                    DrawColourSection(recentCopy.Count, i => recentCopy[i], cols, ref yOffset, false);
                }
            }
            finally
            {
                GUI.EndGroup();
            }
        }

        private void DrawColourSection(int count, Func<int, Color> colorGetter, int cols, ref float yOffset, bool pinnedSection)
        {
            if (count == 0)
            {
                return;
            }

            for (int i = 0; i < count; i++)
            {
                int col = i % cols;
                int row = i / cols;
                Rect rect = new Rect(col * _recentSize, yOffset + row * _recentSize, _recentSize, _recentSize);
                DrawColourSwatch(rect, colorGetter(i), pinnedSection);
            }

            int requiredRows = Mathf.CeilToInt(count / (float)cols);
            yOffset += requiredRows * _recentSize;
        }

        private void DrawColourSwatch(Rect rect, Color color, bool fromPinnedSection)
        {
            Widgets.DrawBoxSolid(rect, color);
            if (Mouse.IsOver(rect))
            {
                Widgets.DrawBox(rect);
            }

            bool used = false;
            Rect pinRect = new Rect(rect.xMax - 12f, rect.y + 2f, 10f, 10f);
            bool pinned = _recentColours.IsPinned(color);
            if (fromPinnedSection || Mouse.IsOver(rect))
            {
                bool canPin = pinned || _recentColours.CanPin();
                DrawPinIcon(pinRect, pinned, canPin);

                if (canPin && Widgets.ButtonInvisible(pinRect))
                {
                    if (pinned)
                    {
                        _recentColours.Unpin(color);
                    }
                    else
                    {
                        _recentColours.Pin(color);
                    }
                    used = true;
                }

                if (!canPin)
                {
                    TooltipHandler.TipRegion(pinRect, "Pin limit reached (max 9)");
                }
            }

            if (!used && Widgets.ButtonInvisible(rect))
            {
                tempColour = color;
                NotifyRGBUpdated();
            }
        }

        private void DrawPinIcon(Rect rect, bool active, bool canPin = true)
        {
            if (rect.width <= 0f || rect.height <= 0f)
            {
                return;
            }

            var oldFont = Text.Font;
            var oldAnchor = Text.Anchor;
            var oldColor = GUI.color;

            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.MiddleCenter;

            if (!canPin)
            {
                GUI.color = new Color(1f, 1f, 1f, 0.2f);
            }
            else
            {
                GUI.color = active ? Color.yellow : new Color(1f, 1f, 1f, 0.4f);
            }

            Widgets.Label(rect, active ? "*" : "+");

            GUI.color = oldColor;
            Text.Font = oldFont;
            Text.Anchor = oldAnchor;
        }


        public static Color HSVAToRGB(float H, float S, float V, float A)
        {
            Color color = Color.HSVToRGB(H, S, V, true);
            color.a = A;
            return color;
        }

        public void HueAction(float pos)
        {
            float hue = Mathf.Clamp(1f - UnitsPerPixel * pos, 0f, 1f);
            _huePosition = pos;
            if (hue != _h) H = hue;
        }

        public void NotifyHexUpdated()
        {
            Debug($"HEX updated ({Hex})");

            if (ColorUtility.TryParseHtmlString(_hex, out Color color))
            {
                // set rgb colour;
                tempColour = color;

                // do all the rgb update actions
                NotifyRGBUpdated();

                // also set RGB text fields
                RedField.Value = tempColour.r;
                GreenField.Value = tempColour.g;
                BlueField.Value = tempColour.b;
            }
        }

        public void NotifyHSVUpdated()
        {
            Debug($"HSV updated: ({_h}, {_s}, {_v})");

            // update rgb colour
            Color color = Color.HSVToRGB(H, S, V, true);
            color.a = A;
            tempColour = color;

            // set the colour block
            CreatePreviewBG(ref _tempPreviewBG, tempColour);
            SetPickerPositions();

            // update text fields
            RedField.Value = tempColour.r;
            GreenField.Value = tempColour.g;
            BlueField.Value = tempColour.b;
            HueField.Value = H;
            SaturationField.Value = S;
            ValueField.Value = V;
            Alpha1Field.Value = A;
            Alpha2Field.Value = A;
            HexField.Value = Hex;
        }

        public void NotifyRGBUpdated()
        {
            Debug($"RGB updated: ({R}, {G}, {B})");

            // Set HSV from RGB
            Color.RGBToHSV(tempColour, out _h, out _s, out _v);

            // rebuild textures
            CreateColourPickerBG();
            CreateHuePickerBG();
            CreateAlphaPickerBG();

            // set the colour block
            CreatePreviewBG(ref _tempPreviewBG, tempColour);
            SetPickerPositions();

            // Preserve a channel field's input buffer when it already has the new value.
            if (RedField.Value != R) RedField.Value = R;
            if (GreenField.Value != G) GreenField.Value = G;
            if (BlueField.Value != B) BlueField.Value = B;
            HueField.Value = H;
            SaturationField.Value = S;
            ValueField.Value = V;
            Alpha1Field.Value = A;
            Alpha2Field.Value = A;
            HexField.Value = Hex;
        }

#if RWT_HAS_COLOR_PICKER_ACCEPT_CANCEL
        public override void OnAcceptKeyPressed()
        {
            base.OnAcceptKeyPressed();
            SetColor(false);
        }

        public override void OnCancelKeyPressed()
        {
            Event.current.Use();
            onCancel?.Invoke();
            base.OnCancelKeyPressed();
        }
#endif

#if RWT_HAS_COLOR_PICKER_CLICK_OUTSIDE
        public override void Notify_ClickOutsideWindow()
        {
            onCancel?.Invoke();
            base.Notify_ClickOutsideWindow();
        }
#endif

        public override void PostClose()
        {
            base.PostClose();
            onPostClose?.Invoke();
            DisposeGeneratedTextures();
        }

        public void PickerAction(Vector2 pos)
        {
            float saturation = UnitsPerPixel * pos.x;
            float value = 1f - UnitsPerPixel * pos.y;
            _position = pos;
            if (saturation == _s && value == _v) return;

            _s = saturation;
            _v = value;
            CreateAlphaPickerBG();
            NotifyHSVUpdated();
        }

        public override void PreOpen()
        {
            base.PreOpen();
            NotifyHSVUpdated();
        }

        public void SetColor(bool closing)
        {
            curColour = tempColour;
            _recentColours.Add(tempColour);
            _callback?.Invoke(curColour, closing);
            CreatePreviewBG(ref _previewBG, tempColour);
        }

        protected override void SetInitialSizeAndPosition()
        {
            // get position based on requested size and position, limited by screen space.
            Vector2 size = new Vector2(
                Mathf.Min(InitialSize.x, Verse.UI.screenWidth),
                Mathf.Min(InitialSize.y, Verse.UI.screenHeight - 35f));

            Vector2 position = new Vector2(
                Mathf.Max(0f, Mathf.Min(InitialPosition.x, Verse.UI.screenWidth - size.x)),
                Mathf.Max(0f, Mathf.Min(InitialPosition.y, Verse.UI.screenHeight - size.y)));

            windowRect = new Rect(position.x, position.y, size.x, size.y);
        }
#endif

        public void SetPickerPositions()
        {
            // set slider positions
            _huePosition = (1f - H) / UnitsPerPixel;
            _position.x = S / UnitsPerPixel;
            _position.y = (1f - V) / UnitsPerPixel;
            _alphaPosition = (1f - A) / UnitsPerPixel;
        }

        private void DisposeGeneratedTextures()
        {
            DestroyTexture(ref _colourPickerBG);
            DestroyTexture(ref _huePickerBG);
            DestroyTexture(ref _alphaPickerBG);
            DestroyTexture(ref _tempPreviewBG);
            DestroyTexture(ref _previewBG);
            DestroyTexture(ref _pickerAlphaBG);
            DestroyTexture(ref _sliderAlphaBG);
            DestroyTexture(ref _previewAlphaBG);
        }

        private static void DestroyTexture(ref Texture2D tex)
        {
            if (tex == null)
            {
                return;
            }

            Object.Destroy(tex);
            tex = null;
        }

        private void SwapTexture(ref Texture2D tex, Texture2D newTex)
        {
            DestroyTexture(ref tex);
            tex = newTex;
        }

        private enum controls
        {
            colourPicker,
            huePicker,
            alphaPicker,
            none
        }
    }
}
