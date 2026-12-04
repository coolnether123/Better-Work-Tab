using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Verse;

namespace Spine.UI.SettingsFramework
{
    public static class SettingsScribe
    {
        private static readonly MethodInfo ScribeValuesLookMethod = typeof(Scribe_Values)
            .GetMethods()
            .First(method =>
            {
                if (method.Name != "Look" || !method.IsGenericMethodDefinition)
                {
                    return false;
                }

                ParameterInfo[] parameters = method.GetParameters();
                return parameters.Length >= 3 &&
                    parameters[0].ParameterType.IsByRef &&
                    object.Equals(parameters[1].ParameterType, typeof(string));
            });

        public static void ScribeAll(object settings, IEnumerable<SettingDefinition> definitions)
        {
            if (settings == null || definitions == null)
            {
                return;
            }

            IReadOnlyList<SettingDefinition> definitionList =
                LegacyReadOnlyCollections.WrapList(definitions);
            // ScribeAll is also a public direct entry point. Keep preparation
            // here so derived defaults and sort keys exist before persistence;
            // callers such as ModSettingsFacade must not prepare a second time.
            SettingsPreparation.Prepare(settings, definitionList);
            Type settingsType = settings.GetType();
            object pristine = null;
            foreach (SettingDefinition def in definitionList)
            {
                if (def == null ||
                    def.Classification == SettingClassification.State ||
                    def.DisableAutoScribe ||
                    string.IsNullOrEmpty(def.FieldName))
                {
                    continue;
                }

                FieldInfo field = settingsType.GetField(def.FieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (LegacyBcl.IsNull(field) || typeof(IEnumerable).IsAssignableFrom(field.FieldType) && !object.Equals(field.FieldType, typeof(string)))
                {
                    continue;
                }

                object defaultValue = def.ScribeDefaultOverride ?? def.DefaultValue;
                if (defaultValue != null && !field.FieldType.IsInstanceOfType(defaultValue))
                {
                    if (pristine == null) pristine = Activator.CreateInstance(settingsType);
                    defaultValue = field.GetValue(pristine);
                }

                string scribeKey = string.IsNullOrEmpty(def.ScribeKey) ? def.FieldName : def.ScribeKey;
                object[] args = CreateScribeArgs(field.GetValue(settings), scribeKey, defaultValue);
                ScribeValuesLookMethod.MakeGenericMethod(field.FieldType).Invoke(null, args);
                field.SetValue(settings, args[0]);
            }
        }

        public static IReadOnlyCollection<string> ApplyPreferenceDefaults(
            object settings,
            IEnumerable<SettingDefinition> definitions)
        {
            var changedFields = new HashSet<string>();
            if (settings == null || definitions == null)
            {
                return LegacyReadOnlyCollections.WrapCollection(changedFields);
            }

            IReadOnlyList<SettingDefinition> definitionList =
                LegacyReadOnlyCollections.WrapList(definitions);
            SettingsPreparation.Prepare(settings, definitionList);
            Type settingsType = settings.GetType();
            foreach (SettingDefinition def in definitionList)
            {
                if (def == null ||
                    def.Classification == SettingClassification.State ||
                    def.DefaultValue == null ||
                    string.IsNullOrEmpty(def.FieldName))
                {
                    continue;
                }

                FieldInfo field = settingsType.GetField(def.FieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (LegacyBcl.IsNull(field) || !field.FieldType.IsInstanceOfType(def.DefaultValue))
                {
                    continue;
                }

                if (Equals(field.GetValue(settings), def.DefaultValue))
                {
                    continue;
                }

                field.SetValue(settings, def.DefaultValue);
                changedFields.Add(def.FieldName);
            }

            return LegacyReadOnlyCollections.WrapCollection(changedFields);
        }

        /// <summary>
        /// Runs the registered runtime reactions for preference fields after a bulk update.
        /// Every matching definition is notified because duplicate field registrations can
        /// contribute distinct integration or cache-invalidation behavior.
        /// </summary>
        public static void NotifyPreferenceChanges(
            object settings,
            IEnumerable<SettingDefinition> definitions,
            IEnumerable<string> changedFields = null)
        {
            if (settings == null || definitions == null)
            {
                return;
            }

            HashSet<string> changedFieldSet = changedFields == null
                ? null
                : new HashSet<string>(changedFields);
            if (changedFieldSet != null && changedFieldSet.Count == 0)
            {
                return;
            }

            foreach (SettingDefinition def in definitions)
            {
                if (def == null ||
                    string.IsNullOrEmpty(def.FieldName) ||
                    changedFieldSet != null && !changedFieldSet.Contains(def.FieldName))
                {
                    continue;
                }

                def.OnChanged?.Invoke(settings);
            }
        }

        public static string EffectiveScribeKey(SettingDefinition def)
        {
            if (def == null || string.IsNullOrEmpty(def.FieldName))
            {
                return null;
            }

            return string.IsNullOrEmpty(def.ScribeKey) ? def.FieldName : def.ScribeKey;
        }

        private static object[] CreateScribeArgs(object value, string scribeKey, object defaultValue)
        {
            ParameterInfo[] parameters = ScribeValuesLookMethod.GetParameters();
            object[] args = new object[parameters.Length];
            args[0] = value;
            args[1] = scribeKey;
            args[2] = defaultValue;

            for (int i = 3; i < args.Length; i++)
            {
                args[i] = parameters[i].DefaultValue == DBNull.Value ? Type.Missing : parameters[i].DefaultValue;
            }

            return args;
        }
    }
}
