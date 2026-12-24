using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;

namespace PangeaSkirmish.EditorTools
{
    /// <summary>Cria o mixer (grupo Musica, snapshots Normal/Reacao) e o perfil da música da batalha.
    /// O Unity não tem API pública para criar mixer: usa a interna por reflexão.</summary>
    public static class BattleMusicSetup
    {
        private const string Dir = "Assets/Resources/Audio/";
        private const float ReactionCutoff = 800f;

        [MenuItem("Pangea/Criar música da batalha (mixer + perfil)")]
        public static void Create()
        {
            if (AssetDatabase.LoadAssetAtPath<AudioMixer>(Dir + "BattleMusic.mixer") == null) CreateMixer();
            if (AssetDatabase.LoadAssetAtPath<BattleMusicProfile>(Dir + "BattleMusicProfile.asset") == null)
            {
                var p = ScriptableObject.CreateInstance<BattleMusicProfile>();
                p.clip = AssetDatabase.LoadAssetAtPath<AudioClip>(Dir + "dobrado220_1942.mp3");
                AssetDatabase.CreateAsset(p, Dir + "BattleMusicProfile.asset");
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[BattleMusicSetup] pronto");
        }

        private static void CreateMixer()
        {
            var asm = typeof(UnityEditor.Editor).Assembly;
            var tController = asm.GetType("UnityEditor.Audio.AudioMixerController", true);
            var tEffect = asm.GetType("UnityEditor.Audio.AudioMixerEffectController", true);
            var tGroupPath = asm.GetType("UnityEditor.Audio.AudioGroupParameterPath", false);
            const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

            object Call(object target, Type type, string name, params object[] args)
            {
                var m = type.GetMethods(Any).First(x => x.Name == name && x.GetParameters().Length == args.Length);
                return m.Invoke(target, args);
            }
            object Get(object target, string name) => target.GetType().GetProperty(name, Any).GetValue(target);
            void Set(object target, string name, object value) => target.GetType().GetProperty(name, Any).SetValue(target, value);

            var mixer = Call(null, tController, "CreateMixerControllerAtPath", Dir + "BattleMusic.mixer");
            var master = Get(mixer, "masterGroup");
            var group = Call(mixer, tController, "CreateNewGroup", "Musica", false);
            Call(mixer, tController, "AddChildToParent", group, master);
            Call(mixer, tController, "SanitizeGroupViews");
            try { Call(mixer, tController, "AddGroupToCurrentView", group); }
            catch (TargetInvocationException) { }   // só a visibilidade na janela Audio Mixer

            var lowpass = Activator.CreateInstance(tEffect, new object[] { "Lowpass" });
            Call(mixer, tController, "AddNewSubAsset", lowpass, false);
            Call(lowpass, tEffect, "PreallocateGUIDs");
            var effects = (Array)Get(group, "effects");
            Call(group, group.GetType(), "InsertEffect", lowpass, effects.Length);

            var snapshots = (Array)Get(mixer, "snapshots");
            var normal = snapshots.GetValue(0);
            ((UnityEngine.Object)normal).name = "Normal";
            Set(mixer, "TargetSnapshot", normal);
            Call(lowpass, tEffect, "SetValueForParameter", mixer, normal, "Cutoff freq", 22000f);
            Call(mixer, tController, "CloneNewSnapshotFromTarget", false);
            var reaction = ((Array)Get(mixer, "snapshots")).GetValue(1);
            ((UnityEngine.Object)reaction).name = "Reacao";
            Call(lowpass, tEffect, "SetValueForParameter", mixer, reaction, "Cutoff freq", ReactionCutoff);
            Set(mixer, "TargetSnapshot", normal);
            Set(mixer, "startSnapshot", normal);

            // A transição do filtro acontece em câmera lenta: tem que correr em tempo real.
            ((AudioMixer)mixer).updateMode = AudioMixerUpdateMode.UnscaledTime;
            EditorUtility.SetDirty((UnityEngine.Object)mixer);
        }
    }
}
