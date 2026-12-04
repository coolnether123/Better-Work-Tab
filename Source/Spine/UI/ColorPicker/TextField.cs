// TextField.cs
// Copyright Karel Kroeze, 2018-2018

using System;
using UnityEngine;
using Verse;

namespace Spine.UI.ColourPicker
{
    public class TextField<T> {
        private T _value;
        private readonly string _id;
        private string _temp;
        private readonly Func<string, bool> _validator;
        private readonly Func<string, T> _parser;
        private readonly Func<T, string> _toString;
        private readonly Action<T> _callback;
        private readonly bool _spinner;

        public TextField(T value, string id, Action<T> callback, Func<string, T> parser = null,
            Func<string, bool> validator = null, Func<T, string> toString = null, bool spinner = false) {
            _value = value;
            _id = id;
            _temp = toString?.Invoke(value) ?? Convert.ToString(value);
            _callback = callback;
            _validator = validator;
            _parser = parser;
            _toString = toString;
            _spinner = spinner;
        }

        public T Value {
            get => _value;
            set {
                _value = value;
                _temp = _toString?.Invoke(value) ?? Convert.ToString(value);
            }
        }

        public static TextField<float> Float01(float value, string id, Action<float> callback) {
            return new TextField<float>(value, id, callback, float.Parse, Validate01, f => Round(f).ToString(), true);
        }

        public static TextField<string> Hex(string value, string id, Action<string> callback) {
            return new TextField<string>(value, id, callback, hex => hex, ValidateHex);
        }

        public void Draw(Rect rect) {
            bool valid = _validator?.Invoke( _temp ) ?? true;
            Color previousColor = GUI.color;
            string temp;
            try {
                GUI.color = valid ? previousColor : Color.red;
                GUI.SetNextControlName(_id);
                temp = Widgets.TextField(rect, _temp);
            } finally {
                GUI.color = previousColor;
            }

            if (temp != _temp) {
                _temp = temp;
                if (_validator?.Invoke(_temp) ?? true) {
                    if (_parser == null) return;
                    _value = _parser(_temp);
                    _callback?.Invoke(_value);
                }
            }
        }

        private static bool Validate01(string value) {
            if (!float.TryParse(value, out float parsed)) {
                return false;
            }

            return parsed >= 0f && parsed <= 1f;
        }

        private static bool ValidateHex(string value) {
            return ColorUtility.TryParseHtmlString(value, out _);
        }

        private static float Round(float value, int digits = 2) {
            float exponent = Mathf.Pow( 10, digits );
            return Mathf.RoundToInt(value * exponent) / exponent;
        }
    }
}
