using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace PangeaSkirmish.EditorTools
{
    /// <summary>Gera os arquivos compactos de animação (<see cref="PoseBank"/>) a partir dos FBX. Rode de novo sempre que um FBX desses mudar.</summary>
    public static class PoseBankPacker
    {
        public static readonly string[] Bodies = { "Aventureiro", "Mago", "Guerreiro", "Tanque", "Arqueira" };
        /// <summary>Um arquivo por elemento: o nome no FBX e o campo em <see cref="WeaponClips"/>.</summary>
        public static readonly string[] Elements = { "Fogo", "Agua", "Terra", "Ar", "Magico" };
        public static PoseBank BankOf(WeaponClips c, string element) => element == "Fogo" ? c.Fire : element == "Agua" ? c.Water : element == "Terra" ? c.Earth : element == "Ar" ? c.Air : c.Arcane;
        private static void SetBank(WeaponClips c, string element, PoseBank b) { if (element == "Fogo") c.Fire = b; else if (element == "Agua") c.Water = b; else if (element == "Terra") c.Earth = b; else if (element == "Ar") c.Air = b; else c.Arcane = b; }
        public static string Source(string body, string element = "Fogo") => $"Assets/Art/Characters/{body}/{body}_{element}.fbx";
        public static string Target(string body, string element = "Fogo") => $"Assets/Art/Characters/{body}/{body}_{element}.asset";
        public static AnimationClip[] ClipsOf(string body, string element = "Fogo") => AssetDatabase.LoadAllAssetsAtPath(Source(body, element)).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__")).OrderBy(c => c.name, System.StringComparer.Ordinal).ToArray();

        [MenuItem("Pangea/Animações/Empacotar as magias")]
        public static void PackAll()
        {
            foreach (var element in Elements)
            foreach (var body in Bodies)
            {
                if (AssetDatabase.LoadAssetAtPath<GameObject>(Source(body, element)) == null) continue;
                // As poses são tiradas numa cópia solta: amostrar no próprio prefab gravaria a última pose como descanso do corpo.
                string prefab = $"Assets/Resources/Models/Base/{body}Fbx.prefab"; var actor = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(prefab));
                try
                {
                    var bank = AssetDatabase.LoadAssetAtPath<PoseBank>(Target(body, element)); if (bank == null) { bank = ScriptableObject.CreateInstance<PoseBank>(); AssetDatabase.CreateAsset(bank, Target(body, element)); }
                    Pack(bank, actor.GetComponentInChildren<Animator>().transform, ClipsOf(body, element)); EditorUtility.SetDirty(bank);
                    long bytes = bank.Clips.Sum(c => c.turns.Length * 2L + c.places.Length * 12L); Debug.Log($"[Poses] {body} {element}: {bank.Clips.Length} clipes, {bank.Bones.Length} ossos, {bytes / 1024} KB");
                    if (BankOf(AssetDatabase.LoadAssetAtPath<GameObject>(prefab).GetComponentInChildren<WeaponClips>(), element) == bank) continue;
                    var root = PrefabUtility.LoadPrefabContents(prefab); SetBank(root.GetComponentInChildren<WeaponClips>(), element, bank); PrefabUtility.SaveAsPrefabAsset(root, prefab); PrefabUtility.UnloadPrefabContents(root);
                }
                finally { Object.DestroyImmediate(actor); }
            }
            AssetDatabase.SaveAssets();
        }

        /// <summary>Amostra cada clipe a 30 quadros por segundo no corpo dado. Osso que não muda guarda uma pose só.</summary>
        public static void Pack(PoseBank bank, Transform root, AnimationClip[] clips)
        {
            var paths = new SortedSet<string>(System.StringComparer.Ordinal);
            foreach (var c in clips) foreach (var b in AnimationUtility.GetCurveBindings(c)) if (b.type == typeof(Transform) && b.path != "" && root.Find(b.path) != null) paths.Add(b.path);
            bank.Bones = paths.ToArray(); var bones = bank.Bind(root); int n = bones.Length; var made = new List<PoseBank.Clip>();
            foreach (var c in clips)
            {
                int frames = Mathf.RoundToInt(c.length * PoseBank.Rate) + 1; var q = new Quaternion[frames, n]; var p = new Vector3[frames, n];
                for (int f = 0; f < frames; f++)
                {
                    c.SampleAnimation(root.gameObject, c.length * f / (frames - 1));
                    for (int i = 0; i < n; i++) { q[f, i] = bones[i].localRotation; p[f, i] = bones[i].localPosition; if (f > 0 && Quaternion.Dot(q[f, i], q[f - 1, i]) < 0f) { var v = q[f, i]; q[f, i] = new Quaternion(-v.x, -v.y, -v.z, -v.w); } }
                }
                var turning = new List<int>(); var sliding = new List<int>();
                for (int i = 0; i < n; i++)
                {
                    float turn = 0f, slide = 0f; for (int f = 1; f < frames; f++) { turn = Mathf.Max(turn, Quaternion.Angle(q[0, i], q[f, i])); slide = Mathf.Max(slide, (p[0, i] - p[f, i]).magnitude); }
                    if (turn > 0.02f) turning.Add(i); if (slide > 1e-5f) sliding.Add(i);
                }
                var turns = new List<short>(); var places = new List<Vector3>();
                for (int i = 0; i < n; i++) { PoseBank.Write(turns, q[0, i]); places.Add(p[0, i]); }
                for (int f = 0; f < frames; f++) { foreach (int i in turning) PoseBank.Write(turns, q[f, i]); foreach (int i in sliding) places.Add(p[f, i]); }
                made.Add(new PoseBank.Clip { name = c.name, length = c.length, frames = frames, turning = turning.ToArray(), sliding = sliding.ToArray(), turns = turns.ToArray(), places = places.ToArray() });
            }
            bank.Clips = made.ToArray();
        }
    }
}
