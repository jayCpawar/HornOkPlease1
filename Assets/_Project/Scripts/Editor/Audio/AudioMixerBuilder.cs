using System;
using System.IO;
using System.Reflection;
using KalyanRush.Presentation.Audio;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Reflection-based Editor builder for <c>KalyanRushMixer.mixer</c> and <c>AudioCueLibrary.asset</c>.
    /// Creates the Master -> Music / Effects -> (SFX, Ambience) hierarchy, attaches Lowpass Simple
    /// on Music, exposes MusicVolume / EffectsVolume / MusicLowPassCutoff, and validates round-trip.
    /// </summary>
    public static class AudioMixerBuilder
    {
        public const string MixerAssetPath = "Assets/_Project/Audio/Mixer/KalyanRushMixer.mixer";
        public const string CueLibraryAssetPath = "Assets/_Project/Configs/Audio/AudioCueLibrary.asset";

        private const string AudioRootDir = "Assets/_Project/Audio";
        private const string VefectsWindPath = "Assets/Vefects/Wind VFX URP/SFX/SFX_Vefects_Wind_VFX_Wind_Loop_01.wav";

        [MenuItem("Tools/Kalyan Rush/Audio/Build AudioMixer")]
        public static void BuildAudioMixerMenu()
        {
            BuildAndValidateMixer();
        }

        [MenuItem("Tools/Kalyan Rush/Audio/Build Cue Library")]
        public static void BuildCueLibraryMenu()
        {
            BuildOrUpdateCueLibrary();
        }

        public static AudioMixer BuildAndValidateMixer()
        {
            EnsureFolderHierarchy("Assets/_Project/Audio/Mixer");

            Assembly editorAsm = typeof(UnityEditor.Editor).Assembly;
            Type controllerType = FindEditorType(editorAsm, "UnityEditor.Audio.AudioMixerController");
            Type groupType = FindEditorType(editorAsm, "UnityEditor.Audio.AudioMixerGroupController");
            Type effectType = FindEditorType(editorAsm, "UnityEditor.Audio.AudioMixerEffectController");
            Type snapshotType = FindEditorType(editorAsm, "UnityEditor.Audio.AudioMixerSnapshotController");

            if (controllerType == null || groupType == null || effectType == null)
            {
                Debug.LogError("[AudioMixerBuilder] Failed to locate UnityEditor.Audio internal types via reflection.");
                return null;
            }

            if (File.Exists(MixerAssetPath))
            {
                AssetDatabase.DeleteAsset(MixerAssetPath);
            }

            object controller = CreateControllerAtPath(controllerType, MixerAssetPath);
            if (controller == null)
            {
                Debug.LogError("[AudioMixerBuilder] Failed to create AudioMixerController instance.");
                return null;
            }

            object masterGroup = GetPropertyOrFieldValue(controller, "masterGroup");
            if (masterGroup == null)
            {
                Debug.LogError("[AudioMixerBuilder] Created AudioMixerController has null masterGroup.");
                return null;
            }

            // Build hierarchy:
            // Master
            //  ├── Music (Attenuation + Lowpass Simple)
            //  └── Effects (Attenuation)
            //       ├── SFX
            //       └── Ambience
            object musicGroup = CreateChildGroup(controllerType, controller, masterGroup, "Music");
            object effectsGroup = CreateChildGroup(controllerType, controller, masterGroup, "Effects");
            CreateChildGroup(controllerType, controller, effectsGroup, "SFX");
            CreateChildGroup(controllerType, controller, effectsGroup, "Ambience");

            // Ensure Music and Effects have Attenuation effects
            object musicAtten = FindOrCreateEffect(controller, groupType, effectType, musicGroup, "Attenuation", insertIndex: 0);
            object effectsAtten = FindOrCreateEffect(controller, groupType, effectType, effectsGroup, "Attenuation", insertIndex: 0);

            // Add Lowpass Simple onto Music group after Attenuation
            object musicLowpass = FindOrCreateEffect(controller, groupType, effectType, musicGroup, "Lowpass Simple", insertIndex: -1);

            // Unity 6 requires PreallocateGUIDs before querying group/effect parameter GUIDs
            PreallocateGUIDs(groupType, musicGroup);
            PreallocateGUIDs(groupType, effectsGroup);
            PreallocateGUIDs(effectType, musicAtten);
            PreallocateGUIDs(effectType, effectsAtten);
            PreallocateGUIDs(effectType, musicLowpass);

            // Retrieve initial snapshot
            object startSnapshot = GetStartSnapshot(controller, controllerType, snapshotType);

            // Set sensible defaults before exposing (Unity 6 uses group.SetValueForVolume)
            SetGroupVolumeDefault(groupType, musicGroup, controller, startSnapshot, 0f);
            SetGroupVolumeDefault(groupType, effectsGroup, controller, startSnapshot, 0f);
            SetEffectParamDefault(effectType, musicAtten, controller, startSnapshot, "Volume", 0f);
            SetEffectParamDefault(effectType, effectsAtten, controller, startSnapshot, "Volume", 0f);
            SetEffectParamDefault(effectType, musicLowpass, controller, startSnapshot, "Cutoff freq", 22000f);

            // Expose parameters with exact contract names
            ExposeGroupVolumeParameter(editorAsm, controllerType, controller, groupType, musicGroup, effectType, musicAtten, "MusicVolume");
            ExposeGroupVolumeParameter(editorAsm, controllerType, controller, groupType, effectsGroup, effectType, effectsAtten, "EffectsVolume");
            ExposeEffectParameter(editorAsm, controllerType, controller, groupType, musicGroup, effectType, musicLowpass, "Cutoff freq", "MusicLowPassCutoff");

            // Mark dirty & save
            UnityEngine.Object controllerObj = controller as UnityEngine.Object;
            if (controllerObj != null)
            {
                EditorUtility.SetDirty(controllerObj);
            }
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            AudioMixer mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(MixerAssetPath);
            if (mixer == null)
            {
                Debug.LogError($"[AudioMixerBuilder] Reloaded AudioMixer is null at {MixerAssetPath}");
                return null;
            }

            // Initialize defaults through public API and persist
            mixer.SetFloat("MusicVolume", 0f);
            mixer.SetFloat("EffectsVolume", 0f);
            mixer.SetFloat("MusicLowPassCutoff", 22000f);
            EditorUtility.SetDirty(mixer);
            AssetDatabase.SaveAssets();

            ValidateMixer(mixer);
            return mixer;
        }

        public static void ValidateMixer(AudioMixer mixer)
        {
            if (mixer == null)
            {
                throw new InvalidOperationException("[AudioMixerBuilder] AudioMixer is null during validation.");
            }

            AssertGroupExists(mixer, "Master/Music");
            AssertGroupExists(mixer, "Master/Effects");
            AssertGroupExists(mixer, "Master/Effects/SFX");
            AssertGroupExists(mixer, "Master/Effects/Ambience");

            AssertFloatRoundTrip(mixer, "MusicVolume", -12f, 0f);
            AssertFloatRoundTrip(mixer, "EffectsVolume", -6f, 0f);
            AssertFloatRoundTrip(mixer, "MusicLowPassCutoff", 650f, 22000f);

            Debug.Log("[AudioMixerBuilder] Validated KalyanRushMixer.mixer: groups and exposed parameters (MusicVolume, EffectsVolume, MusicLowPassCutoff) passed round-trip.");
        }

        public static AudioCueLibrarySO BuildOrUpdateCueLibrary()
        {
            EnsureFolderHierarchy("Assets/_Project/Configs/Audio");

            AudioCueLibrarySO lib = AssetDatabase.LoadAssetAtPath<AudioCueLibrarySO>(CueLibraryAssetPath);
            if (lib == null)
            {
                lib = ScriptableObject.CreateInstance<AudioCueLibrarySO>();
                AssetDatabase.CreateAsset(lib, CueLibraryAssetPath);
            }

            lib.menuGrooveBgm = LoadClip($"{AudioRootDir}/BGM/BGM_MenuGroove.ogg");
            lib.arcadeRaceBgm = LoadClip($"{AudioRootDir}/BGM/BGM_ArcadeRace.ogg");
            lib.urbanTrafficAmbience = LoadClip($"{AudioRootDir}/Ambience/AMB_UrbanTraffic.ogg");

            lib.scootyEngineLoop = LoadClip($"{AudioRootDir}/SFX/SFX_Scooty_Engine.ogg");
            lib.windRushLoop = AssetDatabase.LoadAssetAtPath<AudioClip>(VefectsWindPath);
            lib.driftScreechLoop = LoadClip($"{AudioRootDir}/SFX/SFX_Drift_Screech.ogg");
            lib.boostIgnition = LoadClip($"{AudioRootDir}/SFX/SFX_Boost_Ignition.ogg");
            lib.boostSustainLoop = LoadClip($"{AudioRootDir}/SFX/SFX_Boost_Sustain.ogg");

            lib.crashScrapeVariations = LoadClipPair(
                $"{AudioRootDir}/SFX/SFX_Crash_Scrape_01.ogg",
                $"{AudioRootDir}/SFX/SFX_Crash_Scrape_02.ogg");
            lib.crashHeavyVariations = LoadClipPair(
                $"{AudioRootDir}/SFX/SFX_Crash_Heavy_01.ogg",
                $"{AudioRootDir}/SFX/SFX_Crash_Heavy_02.ogg");

            lib.respawnChime = LoadClip($"{AudioRootDir}/SFX/SFX_Respawn_Chime.ogg");
            lib.nearMissWhoosh = LoadClip($"{AudioRootDir}/SFX/SFX_NearMiss_Whoosh.ogg");

            lib.countdownTick = LoadClip($"{AudioRootDir}/SFX/SFX_Countdown_Tick.ogg");
            lib.countdownGo = LoadClip($"{AudioRootDir}/SFX/SFX_Countdown_Go.ogg");
            lib.lapComplete = LoadClip($"{AudioRootDir}/SFX/SFX_Lap_Complete.ogg");
            lib.finalLapStinger = LoadClip($"{AudioRootDir}/SFX/SFX_FinalLap_Stinger.ogg");
            lib.victoryFanfare = LoadClip($"{AudioRootDir}/SFX/SFX_Victory_Fanfare.ogg");

            lib.uiHover = LoadClip($"{AudioRootDir}/SFX/SFX_UI_Hover.ogg");
            lib.uiClick = LoadClip($"{AudioRootDir}/SFX/SFX_UI_Click.ogg");
            lib.uiPillSelect = LoadClip($"{AudioRootDir}/SFX/SFX_UI_PillSelect.ogg");
            lib.uiToggle = LoadClip($"{AudioRootDir}/SFX/SFX_UI_Toggle.ogg");
            lib.uiSliderTick = LoadClip($"{AudioRootDir}/SFX/SFX_UI_SliderTick.ogg");
            lib.uiBack = LoadClip($"{AudioRootDir}/SFX/SFX_UI_Back.ogg");
            lib.uiModalOpen = LoadClip($"{AudioRootDir}/SFX/SFX_UI_ModalOpen.ogg");
            lib.uiModalClose = LoadClip($"{AudioRootDir}/SFX/SFX_UI_ModalClose.ogg");

            EditorUtility.SetDirty(lib);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log($"[AudioMixerBuilder] Populated AudioCueLibrarySO at {CueLibraryAssetPath}.");
            return lib;
        }

        private static AudioClip LoadClip(string assetPath)
        {
            AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
            if (clip == null)
            {
                Debug.LogWarning($"[AudioMixerBuilder] AudioClip not found at {assetPath}");
            }
            return clip;
        }

        private static AudioClip[] LoadClipPair(string pathA, string pathB)
        {
            AudioClip a = LoadClip(pathA);
            AudioClip b = LoadClip(pathB);
            if (a != null && b != null) return new[] { a, b };
            if (a != null) return new[] { a };
            if (b != null) return new[] { b };
            return Array.Empty<AudioClip>();
        }

        private static Type FindEditorType(Assembly primary, string fullName)
        {
            Type t = primary.GetType(fullName);
            if (t != null) return t;

            Assembly[] all = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < all.Length; i++)
            {
                t = all[i].GetType(fullName);
                if (t != null) return t;
            }
            return null;
        }

        private static object CreateControllerAtPath(Type controllerType, string path)
        {
            MethodInfo createMethod = controllerType.GetMethod(
                "CreateMixerControllerAtPath",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null,
                new[] { typeof(string) },
                null);

            if (createMethod != null)
            {
                object created = createMethod.Invoke(null, new object[] { path });
                if (created != null) return created;
            }

            ScriptableObject instance = ScriptableObject.CreateInstance(controllerType);
            if (instance != null)
            {
                AssetDatabase.CreateAsset(instance, path);
                return instance;
            }
            return null;
        }

        private static object CreateChildGroup(Type controllerType, object controller, object parentGroup, string groupName)
        {
            if (parentGroup == null) return null;

            MethodInfo createGroupMethod = controllerType.GetMethod(
                "CreateNewGroup",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                null,
                new[] { typeof(string), typeof(bool) },
                null);

            object group = null;
            if (createGroupMethod != null)
            {
                group = createGroupMethod.Invoke(controller, new object[] { groupName, false });
            }
            else
            {
                MethodInfo fallbackCreate = controllerType.GetMethod(
                    "CreateNewGroup",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                    null,
                    new[] { typeof(string) },
                    null);
                if (fallbackCreate != null)
                {
                    group = fallbackCreate.Invoke(controller, new object[] { groupName });
                }
            }

            if (group == null)
            {
                Debug.LogError($"[AudioMixerBuilder] Failed to create AudioMixerGroup '{groupName}'.");
                return null;
            }

            EnsureSubAssetAdded(group as UnityEngine.Object, controller as UnityEngine.Object);

            MethodInfo addChildMethod = controllerType.GetMethod(
                "AddChildToParent",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (addChildMethod != null)
            {
                addChildMethod.Invoke(controller, new[] { group, parentGroup });
            }

            return group;
        }

        private static object FindOrCreateEffect(
            object controller,
            Type groupType,
            Type effectType,
            object group,
            string effectName,
            int insertIndex)
        {
            if (group == null) return null;

            Array existing = GetPropertyOrFieldValue(group, "effects") as Array;
            if (existing != null)
            {
                for (int i = 0; i < existing.Length; i++)
                {
                    object eff = existing.GetValue(i);
                    if (eff == null) continue;
                    string n = GetPropertyOrFieldValue(eff, "effectName") as string;
                    if (string.Equals(n, effectName, StringComparison.OrdinalIgnoreCase))
                    {
                        return eff;
                    }
                }
            }

            object newEffect = Activator.CreateInstance(effectType, effectName);
            if (newEffect == null)
            {
                Debug.LogError($"[AudioMixerBuilder] Could not instantiate AudioMixerEffectController '{effectName}'.");
                return null;
            }

            EnsureSubAssetAdded(newEffect as UnityEngine.Object, controller as UnityEngine.Object);

            int targetIndex = insertIndex < 0 ? (existing != null ? existing.Length : 0) : insertIndex;
            MethodInfo insertMethod = groupType.GetMethod(
                "InsertEffect",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

            if (insertMethod != null)
            {
                insertMethod.Invoke(group, new object[] { newEffect, targetIndex });
            }
            else
            {
                MethodInfo addMethod = groupType.GetMethod(
                    "AddEffect",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (addMethod != null)
                {
                    addMethod.Invoke(group, new[] { newEffect });
                }
                else
                {
                    int oldLen = existing != null ? existing.Length : 0;
                    Array resized = Array.CreateInstance(effectType, oldLen + 1);
                    if (existing != null) Array.Copy(existing, resized, oldLen);
                    resized.SetValue(newEffect, oldLen);
                    SetPropertyOrFieldValue(group, "effects", resized);
                }
            }

            return newEffect;
        }

        private static object GetStartSnapshot(object controller, Type controllerType, Type snapshotType)
        {
            object snap = GetPropertyOrFieldValue(controller, "TargetSnapshot")
                          ?? GetPropertyOrFieldValue(controller, "startSnapshot");
            if (snap != null) return snap;

            Array snaps = GetPropertyOrFieldValue(controller, "snapshots") as Array;
            if (snaps != null && snaps.Length > 0)
            {
                return snaps.GetValue(0);
            }

            return null;
        }

        private static void PreallocateGUIDs(Type targetType, object target)
        {
            if (targetType == null || target == null) return;
            MethodInfo prealloc = targetType.GetMethod(
                "PreallocateGUIDs",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                null,
                Type.EmptyTypes,
                null);
            if (prealloc != null)
            {
                prealloc.Invoke(target, null);
            }
        }

        private static void SetGroupVolumeDefault(
            Type groupType,
            object group,
            object controller,
            object snapshot,
            float volumeDb)
        {
            if (groupType == null || group == null || controller == null || snapshot == null) return;

            MethodInfo setVol = groupType.GetMethod(
                "SetValueForVolume",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (setVol != null)
            {
                ParameterInfo[] parms = setVol.GetParameters();
                if (parms.Length == 3)
                {
                    setVol.Invoke(group, new[] { controller, snapshot, volumeDb });
                }
                else if (parms.Length == 2)
                {
                    setVol.Invoke(group, new[] { snapshot, volumeDb });
                }
            }
        }

        private static void SetEffectParamDefault(
            Type effectType,
            object effect,
            object controller,
            object snapshot,
            string paramName,
            float value)
        {
            if (effect == null || controller == null || snapshot == null) return;

            MethodInfo setVal = effectType.GetMethod(
                "SetValueForParameter",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (setVal != null)
            {
                ParameterInfo[] parms = setVal.GetParameters();
                if (parms.Length == 4)
                {
                    setVal.Invoke(effect, new[] { controller, snapshot, paramName, value });
                }
                else if (parms.Length == 3)
                {
                    setVal.Invoke(effect, new[] { snapshot, paramName, value });
                }
            }
        }

        private static void ExposeGroupVolumeParameter(
            Assembly editorAsm,
            Type controllerType,
            object controller,
            Type groupType,
            object group,
            Type effectType,
            object attenEffect,
            string exposedName)
        {
            if (group == null || controller == null) return;

            PreallocateGUIDs(groupType, group);

            // Unity 6: AudioMixerGroupController.GetGUIDForVolume()
            object guidVal = null;
            MethodInfo getVolGuid = groupType.GetMethod(
                "GetGUIDForVolume",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                null,
                Type.EmptyTypes,
                null);
            if (getVolGuid != null)
            {
                guidVal = getVolGuid.Invoke(group, null);
            }

            if (IsGuidEmpty(guidVal) && attenEffect != null)
            {
                guidVal = GetEffectParameterGuid(effectType, attenEffect, "Volume");
            }

            if (!IsGuidEmpty(guidVal))
            {
                // Try Unity 6 AudioMixerController.AddExposedParameter(AudioParameterPath) via AudioGroupParameterPath
                Type groupPathType = FindEditorType(editorAsm, "UnityEditor.Audio.AudioGroupParameterPath");
                if (TryExposeViaParameterPath(controllerType, controller, groupPathType, new[] { group, guidVal }, guidVal, exposedName) ||
                    TryExposeViaParameterPath(controllerType, controller, groupPathType, new[] { group }, guidVal, exposedName))
                {
                    return;
                }

                // Fallback: assign ExposedAudioParameter { guid, name } directly
                if (AddOrAssignExposedAudioParameter(controllerType, controller, guidVal, exposedName))
                {
                    return;
                }
            }

            // Legacy fallback
            if (attenEffect != null)
            {
                ExposeEffectParameter(editorAsm, controllerType, controller, groupType, group, effectType, attenEffect, "Volume", exposedName);
            }
            else
            {
                Debug.LogError($"[AudioMixerBuilder] Failed to expose group volume parameter '{exposedName}'.");
            }
        }

        private static void ExposeEffectParameter(
            Assembly editorAsm,
            Type controllerType,
            object controller,
            Type groupType,
            object group,
            Type effectType,
            object effect,
            string internalParamName,
            string exposedName)
        {
            if (effect == null || controller == null) return;

            PreallocateGUIDs(effectType, effect);

            object guidVal = GetEffectParameterGuid(effectType, effect, internalParamName);

            // Variant A (Unity 6): AudioEffectParameterPath + controller.AddExposedParameter(AudioParameterPath)
            if (!IsGuidEmpty(guidVal))
            {
                Type effectPathType = FindEditorType(editorAsm, "UnityEditor.Audio.AudioEffectParameterPath");
                if (TryExposeViaParameterPath(controllerType, controller, effectPathType, new[] { group, effect, guidVal }, guidVal, exposedName) ||
                    TryExposeViaParameterPath(controllerType, controller, effectPathType, new[] { effect, guidVal }, guidVal, exposedName))
                {
                    return;
                }
            }

            // Variant B (Legacy): controller.AddExposedParameter(AudioMixerEffectController, string)
            MethodInfo add2 = controllerType.GetMethod(
                "AddExposedParameter",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                null,
                new[] { effectType, typeof(string) },
                null);

            if (add2 != null)
            {
                add2.Invoke(controller, new[] { effect, internalParamName });
                RenameLastExposedParameter(controller, exposedName);
                return;
            }

            // Variant C: ExposedAudioParameter { guid, name } via AddExposedParameter(ExposedAudioParameter) or exposedParameters setter
            if (!IsGuidEmpty(guidVal) && AddOrAssignExposedAudioParameter(controllerType, controller, guidVal, exposedName))
            {
                return;
            }

            Debug.LogError($"[AudioMixerBuilder] Cannot expose '{exposedName}' ({internalParamName}): no compatible AudioMixerController/GUID API succeeded.");
        }

        private static object GetEffectParameterGuid(Type effectType, object effect, string internalParamName)
        {
            if (effectType == null || effect == null) return null;

            // Unity 6 uses GetGUIDForParameter(string); older Unity used GetGUIDForMixParameter(string)
            string[] methodNames = { "GetGUIDForParameter", "GetGUIDForMixParameter" };
            for (int i = 0; i < methodNames.Length; i++)
            {
                MethodInfo m = effectType.GetMethod(
                    methodNames[i],
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                    null,
                    new[] { typeof(string) },
                    null);
                if (m != null)
                {
                    object val = m.Invoke(effect, new object[] { internalParamName });
                    if (!IsGuidEmpty(val))
                    {
                        return val;
                    }
                }
            }
            return null;
        }

        private static bool TryExposeViaParameterPath(
            Type controllerType,
            object controller,
            Type concretePathType,
            object[] ctorArgs,
            object guidVal,
            string exposedName)
        {
            if (concretePathType == null || controller == null) return false;

            object pathInstance = TryConstructWithCompatibleArgs(concretePathType, ctorArgs);
            if (pathInstance == null) return false;

            MethodInfo addMethod = FindAddExposedParameterForArg(controllerType, pathInstance.GetType());
            if (addMethod == null) return false;

            Array before = GetPropertyOrFieldValue(controller, "exposedParameters") as Array;
            int prevLen = before != null ? before.Length : 0;

            addMethod.Invoke(controller, new[] { pathInstance });

            Array after = GetPropertyOrFieldValue(controller, "exposedParameters") as Array;
            int nextLen = after != null ? after.Length : 0;
            if (nextLen > prevLen)
            {
                if (!RenameExposedParameterByGuid(controller, guidVal, exposedName))
                {
                    RenameLastExposedParameter(controller, exposedName);
                }
                return true;
            }

            return false;
        }

        private static object TryConstructWithCompatibleArgs(Type targetType, object[] args)
        {
            ConstructorInfo[] ctors = targetType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            for (int i = 0; i < ctors.Length; i++)
            {
                ParameterInfo[] parms = ctors[i].GetParameters();
                if (parms.Length != args.Length) continue;

                bool match = true;
                for (int p = 0; p < parms.Length; p++)
                {
                    if (args[p] == null)
                    {
                        if (parms[p].ParameterType.IsValueType) { match = false; break; }
                    }
                    else if (!parms[p].ParameterType.IsInstanceOfType(args[p]))
                    {
                        match = false;
                        break;
                    }
                }

                if (match)
                {
                    return ctors[i].Invoke(args);
                }
            }
            return null;
        }

        private static MethodInfo FindAddExposedParameterForArg(Type controllerType, Type argType)
        {
            MethodInfo[] methods = controllerType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            for (int i = 0; i < methods.Length; i++)
            {
                if (!string.Equals(methods[i].Name, "AddExposedParameter", StringComparison.Ordinal)) continue;
                ParameterInfo[] parms = methods[i].GetParameters();
                if (parms.Length == 1 && parms[0].ParameterType.IsAssignableFrom(argType))
                {
                    return methods[i];
                }
            }
            return null;
        }

        private static bool AddOrAssignExposedAudioParameter(
            Type controllerType,
            object controller,
            object guidVal,
            string exposedName)
        {
            if (IsGuidEmpty(guidVal)) return false;

            Type exposedArrayType = controllerType.GetProperty("exposedParameters", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.PropertyType
                                    ?? controllerType.GetField("exposedParameters", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.FieldType;
            Type exposedElemType = exposedArrayType != null ? exposedArrayType.GetElementType() : null;
            if (exposedElemType == null) return false;

            object paramStruct = Activator.CreateInstance(exposedElemType);
            SetPropertyOrFieldValue(paramStruct, "guid", guidVal);
            SetPropertyOrFieldValue(paramStruct, "name", exposedName);

            MethodInfo add1 = controllerType.GetMethod(
                "AddExposedParameter",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                null,
                new[] { exposedElemType },
                null);

            if (add1 != null)
            {
                Array before = GetPropertyOrFieldValue(controller, "exposedParameters") as Array;
                int prevLen = before != null ? before.Length : 0;
                add1.Invoke(controller, new[] { paramStruct });
                Array after = GetPropertyOrFieldValue(controller, "exposedParameters") as Array;
                if (after != null && after.Length > prevLen)
                {
                    return true;
                }
            }

            Array current = GetPropertyOrFieldValue(controller, "exposedParameters") as Array;
            int len = current != null ? current.Length : 0;
            Array next = Array.CreateInstance(exposedElemType, len + 1);
            if (current != null) Array.Copy(current, next, len);
            next.SetValue(paramStruct, len);
            SetPropertyOrFieldValue(controller, "exposedParameters", next);
            return true;
        }

        private static bool IsGuidEmpty(object guidVal)
        {
            return string.IsNullOrEmpty(NormalizeGuidString(guidVal));
        }

        private static string NormalizeGuidString(object guidVal)
        {
            if (guidVal == null) return string.Empty;
            string s = guidVal.ToString();
            if (string.IsNullOrEmpty(s)) return string.Empty;
            string noHyphens = s.Replace("-", string.Empty);
            return noHyphens.Trim('0').Length == 0 ? string.Empty : noHyphens.ToLowerInvariant();
        }

        private static bool RenameExposedParameterByGuid(object controller, object guidVal, string newName)
        {
            string targetGuid = NormalizeGuidString(guidVal);
            if (string.IsNullOrEmpty(targetGuid)) return false;

            Array arr = GetPropertyOrFieldValue(controller, "exposedParameters") as Array;
            if (arr == null || arr.Length == 0) return false;

            for (int i = 0; i < arr.Length; i++)
            {
                object elem = arr.GetValue(i);
                object elemGuid = GetPropertyOrFieldValue(elem, "guid");
                if (string.Equals(NormalizeGuidString(elemGuid), targetGuid, StringComparison.Ordinal))
                {
                    SetPropertyOrFieldValue(elem, "name", newName);
                    arr.SetValue(elem, i);
                    SetPropertyOrFieldValue(controller, "exposedParameters", arr);
                    return true;
                }
            }
            return false;
        }

        private static void RenameLastExposedParameter(object controller, string newName)
        {
            Array arr = GetPropertyOrFieldValue(controller, "exposedParameters") as Array;
            if (arr == null || arr.Length == 0) return;

            int lastIdx = arr.Length - 1;
            object elem = arr.GetValue(lastIdx);
            SetPropertyOrFieldValue(elem, "name", newName);
            arr.SetValue(elem, lastIdx);
            SetPropertyOrFieldValue(controller, "exposedParameters", arr);
        }

        private static void AssertGroupExists(AudioMixer mixer, string subPath)
        {
            AudioMixerGroup[] groups = mixer.FindMatchingGroups(subPath);
            if (groups == null || groups.Length == 0)
            {
                throw new InvalidOperationException($"[AudioMixerBuilder] Missing expected AudioMixerGroup '{subPath}'.");
            }
        }

        private static void AssertFloatRoundTrip(AudioMixer mixer, string paramName, float testValue, float restoreValue)
        {
            if (!mixer.GetFloat(paramName, out _))
            {
                throw new InvalidOperationException($"[AudioMixerBuilder] Exposed parameter '{paramName}' is not readable via AudioMixer.GetFloat.");
            }
            if (!mixer.SetFloat(paramName, testValue))
            {
                throw new InvalidOperationException($"[AudioMixerBuilder] Exposed parameter '{paramName}' failed AudioMixer.SetFloat.");
            }
            if (!mixer.GetFloat(paramName, out float readBack) || Mathf.Abs(readBack - testValue) > 0.05f)
            {
                throw new InvalidOperationException($"[AudioMixerBuilder] Exposed parameter '{paramName}' round-trip mismatch: expected {testValue}, got {readBack}.");
            }
            mixer.SetFloat(paramName, restoreValue);
        }

        private static void EnsureSubAssetAdded(UnityEngine.Object subAsset, UnityEngine.Object mainAsset)
        {
            if (subAsset == null || mainAsset == null) return;
            if (!EditorUtility.IsPersistent(subAsset))
            {
                AssetDatabase.AddObjectToAsset(subAsset, mainAsset);
            }
        }

        private static object GetPropertyOrFieldValue(object target, string memberName)
        {
            if (target == null) return null;
            Type t = target.GetType();
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            PropertyInfo prop = t.GetProperty(memberName, flags);
            if (prop != null) return prop.GetValue(target);
            FieldInfo field = t.GetField(memberName, flags);
            return field != null ? field.GetValue(target) : null;
        }

        private static void SetPropertyOrFieldValue(object target, string memberName, object value)
        {
            if (target == null) return;
            Type t = target.GetType();
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            PropertyInfo prop = t.GetProperty(memberName, flags);
            if (prop != null && prop.CanWrite)
            {
                prop.SetValue(target, value);
                return;
            }
            FieldInfo field = t.GetField(memberName, flags);
            if (field != null)
            {
                field.SetValue(target, value);
            }
        }

        private static void EnsureFolderHierarchy(string assetFolderPath)
        {
            string[] parts = assetFolderPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = $"{current}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }
                current = next;
            }
        }
    }
}
