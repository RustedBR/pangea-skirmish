// AI/Search/EnemyProfile.cs
// Leitura da ficha e do equipamento de UM inimigo (2026-12-07, Marcus): as táticas da fera (alvo, posição, defesa,
// controle) saem do perfil de cada unidade, não da soma do grupo.

using UnityEngine;

namespace PangeaSkirmish
{
    public readonly struct EnemyProfile
    {
        public readonly bool Ranged;     // arma que alcança além do corpo a corpo
        public readonly bool Caster;     // tem magia de dano e a mente vale mais que o braço
        public readonly int Physical;    // peso do golpe: STR + dano da arma
        public readonly int Magical;     // peso da magia: INT + WIS (só para quem conjura)
        public readonly bool Reaches;    // consegue alcançar a fera em até uma andada

        private EnemyProfile(bool ranged, bool caster, int phys, int mag, bool reaches)
        {
            Ranged = ranged; Caster = caster; Physical = phys; Magical = mag; Reaches = reaches;
        }

        public bool Fragile => Ranged || Caster;   // quem não quer ninguém colado

        /// <summary>Há conjurador hostil ao alcance do golpe (arma + 2) a partir de <paramref name="at"/>? Então só ele leva golpe.</summary>
        public static int CasterInReach(SimState s, int self, Vector2Int at)
        {
            var u = s.Units[self];
            for (int i = 0; i < s.Count; i++)
            {
                var e = s.Units[i];
                if (e.IsDead || !s.Shared.Hostile(self, i) || !Of(s, i, self, at).Caster) continue;
                int g = SimRules.Gap(at, u.Fp, e.Anchor, e.Fp); if (g <= u.RangeFrom(s.Consts, s.Shared.Terrain, at, e.Anchor, e.Fp) + (CandidateGen.Above(s, self, i) ? 0 : 2) && (g <= 1 || !s.Shared.Terrain.ShotBlocked(at, u.Fp, e.Anchor, e.Fp))) return i;   // atrás de parede não é alvo
            }
            return -1;
        }

        public static EnemyProfile Of(SimState s, int enemy, int self, Vector2Int selfAt)
        {
            var e = s.Units[enemy]; var u = s.Units[self]; var c = s.Consts;
            bool caster = e.Info.BestDamageSpell != null && e.S.INT > e.S.STR && e.S.INT >= e.S.AGI;   // empate ou arqueiro ágil = físico
            int range = e.AttackRange(c);
            int reach = e.RangeFrom(c, s.Shared.Terrain, e.Anchor, selfAt, u.Fp);   // com o terreno alto
            if (caster) reach = Mathf.Max(reach, SimRules.SpellReachTo(c, e, s.Field, s.Shared.Terrain, e.Info.BestDamageSpell, e.Anchor, selfAt, u.Fp));
            bool reaches = SimRules.Gap(selfAt, u.Fp, e.Anchor, e.Fp) <= reach + Mathf.Max(1, e.MoveStep(s.Field));
            return new EnemyProfile(range > 1, caster,
                                    caster ? 0 : Mathf.RoundToInt(e.S.STR + e.S.Curve.PerTile(e.S.Curve.Count(3)) * e.S.Curve.Count(3)),
                                    caster ? Mathf.RoundToInt(e.S.INT + e.S.WIS) : 0, reaches);
        }
    }
}
