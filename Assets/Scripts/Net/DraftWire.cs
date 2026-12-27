// Net/DraftWire.cs
// DTOs compactos (JsonUtility + gzip) dos rascunhos da Visão arcana (2026-12-06): pensamento das feras (host → quem
// tem visão) e rascunho dos jogadores (cliente → host → quem tem visão). Só exibição: nunca aplicado a uma Unit.
// Tamanho alvo < 1 KB gz por mensagem.

using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace PangeaSkirmish
{
    [Serializable]
    public class DraftBlockWire
    {
        public int    id;
        /// <summary>ActionType como int.</summary>
        public byte   type;
        public byte   ticks;
        public string spellId;
        public int    boosts;
        public int    wallAct, wallId, wallDir; public List<int> pieces;   // Muralha
        public uint   target;
        public int    tileX, tileY;      // alvo em tile (flag HasTile)
        public int    destX, destY;      // destino da andada / Salto / Passo do vento
        public byte   tiles;             // tiles andados
        public byte   amount;            // Concentrar/Respirar
        /// <summary>Bits: 1 Bonus, 2 Aimed, 4 Carried, 8 Power, 16 HasTargetTile, 32 Vertical.</summary>
        public byte   flags;

        public const byte FBonus = 1, FAimed = 2, FCarried = 4, FPower = 8, FHasTile = 16, FVertical = 32;
    }

    [Serializable]
    public class DraftWire
    {
        public uint unitId;
        public int  posture;
        public int  reaction;
        public int  conf;
        public bool locked;
        /// <summary>DraftSource como byte (0 IA, 1 rascunho humano, 2 humano confirmado).</summary>
        public byte source;
        public int  rev;
        public int  startTick;
        public List<DraftBlockWire> blocks = new List<DraftBlockWire>();

        public static DraftWire FromDraft(PlanDraft d)
        {
            var w = new DraftWire
            {
                unitId = d.UnitId, posture = (int)d.Posture, reaction = (int)d.DefaultReaction,
                conf = Mathf.Clamp(d.ConfidencePct, 0, 100), locked = d.Locked, source = (byte)d.Source,
                rev = d.Rev, startTick = d.StartTick,
            };
            if (d.Blocks != null)
                foreach (var b in d.Blocks)
                {
                    byte f = 0;
                    if (b.Bonus) f |= DraftBlockWire.FBonus;
                    if (b.Aimed) f |= DraftBlockWire.FAimed;
                    if (b.Carried) f |= DraftBlockWire.FCarried;
                    if (b.Power) f |= DraftBlockWire.FPower;
                    if (b.HasTargetTile) f |= DraftBlockWire.FHasTile;
                    if (b.Vertical) f |= DraftBlockWire.FVertical;
                    w.blocks.Add(new DraftBlockWire
                    {
                        id = b.Id, type = (byte)b.Type, ticks = (byte)Mathf.Clamp(b.Ticks, 0, 255),
                        spellId = b.SpellId, boosts = b.Boosts, wallAct = b.WallAct, wallId = b.WallId, wallDir = b.WallDir, pieces = b.Pieces != null ? RoundPlansWire.PackPieces(b.Pieces) : null, target = b.TargetUnitId,
                        tileX = b.TargetTile.x, tileY = b.TargetTile.y, destX = b.Dest.x, destY = b.Dest.y,
                        tiles = (byte)Mathf.Clamp(b.Tiles, 0, 255), amount = (byte)Mathf.Clamp(b.Amount, 0, 255), flags = f,
                    });
                }
            return w;
        }

        /// <summary>Converte para PlanDraft (roundNum vem do envelope). Mantém os ids recebidos (já estáveis).</summary>
        public static PlanDraft ToDraft(DraftWire w, int roundNum)
        {
            var d = new PlanDraft
            {
                UnitId = w.unitId, RoundNum = roundNum, Rev = w.rev, Locked = w.locked,
                Source = (DraftSource)w.source, ConfidencePct = Mathf.Clamp(w.conf, 0, 100),
                Posture = (Posture)w.posture, DefaultReaction = (ReactionKind)w.reaction, StartTick = w.startTick,
            };
            if (w.blocks != null)
                foreach (var b in w.blocks)
                {
                    if (b == null) continue;
                    d.Blocks.Add(new DraftBlock
                    {
                        Id = b.id, Type = (ActionType)b.type, Ticks = Mathf.Max(1, (int)b.ticks), SpellId = string.IsNullOrEmpty(b.spellId) ? null : b.spellId,
                        Boosts = b.boosts, TargetUnitId = b.target, WallAct = b.wallAct, WallId = b.wallId, WallDir = b.wallDir, Pieces = RoundPlansWire.UnpackPieces(b.pieces),
                        TargetTile = new Vector2Int(b.tileX, b.tileY), HasTargetTile = (b.flags & DraftBlockWire.FHasTile) != 0,
                        Dest = new Vector2Int(b.destX, b.destY), Tiles = b.tiles, Amount = b.amount,
                        Bonus = (b.flags & DraftBlockWire.FBonus) != 0, Aimed = (b.flags & DraftBlockWire.FAimed) != 0,
                        Carried = (b.flags & DraftBlockWire.FCarried) != 0, Power = (b.flags & DraftBlockWire.FPower) != 0, Vertical = (b.flags & DraftBlockWire.FVertical) != 0,
                    });
                }
            return d;
        }
    }

    [Serializable]
    public class DraftEnvelopeWire
    {
        public int roundNum;
        /// <summary>Revisão do envelope (monotônica por remetente/rodada).</summary>
        public int rev;
        public List<DraftWire> drafts = new List<DraftWire>();

        public static DraftEnvelopeWire FromDrafts(int roundNum, int rev, IEnumerable<PlanDraft> drafts)
        {
            var e = new DraftEnvelopeWire { roundNum = roundNum, rev = rev };
            if (drafts != null) foreach (var d in drafts) if (d != null) e.drafts.Add(DraftWire.FromDraft(d));
            return e;
        }

        /// <summary>Lista de PlanDraft (RoundNum do envelope).</summary>
        public List<PlanDraft> ToDrafts()
        {
            var l = new List<PlanDraft>();
            if (drafts != null) foreach (var w in drafts) if (w != null) l.Add(DraftWire.ToDraft(w, roundNum));
            return l;
        }

        /// <summary>JSON → UTF8 → gzip (NetCompression).</summary>
        public static byte[] ToGz(DraftEnvelopeWire env) =>
            NetCompression.GzipCompress(Encoding.UTF8.GetBytes(JsonUtility.ToJson(env)));

        /// <summary>gzip → envelope; null se vazio ou corrompido (nunca lança).</summary>
        public static DraftEnvelopeWire FromGz(byte[] gz)
        {
            if (gz == null || gz.Length == 0) return null;
            try { return JsonUtility.FromJson<DraftEnvelopeWire>(Encoding.UTF8.GetString(NetCompression.GzipDecompress(gz))); }
            catch (Exception) { return null; }
        }
    }
}
