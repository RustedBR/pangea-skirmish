using NUnit.Framework;
using UnityEngine;

namespace PangeaSkirmish.Tests
{
    /// <summary>Volumes das camadas da música (2026-12-26): nada para, nada pula, só mistura.</summary>
    public class BattleMusicMixTests
    {
        private BattleMusicProfile _p;
        private BattleMusicMix _m;

        [SetUp] public void Setup() { _p = ScriptableObject.CreateInstance<BattleMusicProfile>(); _m = new BattleMusicMix(_p); }
        [TearDown] public void Down() => Object.DestroyImmediate(_p);

        private float[] Levels(double t) => new[] { _m.Level(0, t), _m.Level(1, t), _m.Level(2, t) };

        [Test]
        public void IntroPlaysWholeBandThenPlanningSoftens()
        {
            _m.Set(MusicState.Intro, 10); _m.Set(MusicState.Planejamento, 10);   // chegam no mesmo quadro
            CollectionAssert.AreEqual(new[] { 1f, 1f, 1f }, Levels(10 + _p.introSeconds - 0.1));
            var after = Levels(10 + _p.introSeconds + _p.planejamento.seconds + 0.1);
            Assert.AreEqual(_p.planejamento.fundo, after[0], 0.001f);
            Assert.AreEqual(_p.planejamento.sopros, after[1], 0.001f);
            Assert.AreEqual(_p.planejamento.percussao, after[2], 0.001f);
        }

        [Test]
        public void ActionsDuringIntroCancelTheSoftPart()
        {
            _m.Set(MusicState.Intro, 0); _m.Set(MusicState.Planejamento, 0); _m.Set(MusicState.Acoes, 4);
            for (double t = 4; t < 40; t += 0.5) CollectionAssert.AreEqual(new[] { 1f, 1f, 1f }, Levels(t));
        }

        [Test]
        public void NoStateMakesAJump()
        {
            var seq = new[] { (0.0, MusicState.Intro), (0.0, MusicState.Planejamento), (15.0, MusicState.Iniciativa), (15.4, MusicState.Acoes),
                              (24.0, MusicState.Planejamento), (25.0, MusicState.Acoes), (30.0, MusicState.FimDeBatalha) };
            int next = 0; float[] last = null;
            for (double t = 0; t < 34; t += 1 / 60.0)
            {
                while (next < seq.Length && seq[next].Item1 <= t) _m.Set(seq[next++].Item2, t);
                var now = Levels(t);
                if (last != null)
                    for (int i = 0; i < 3; i++) Assert.Less(Mathf.Abs(now[i] - last[i]), 0.06f, $"camada {i} pulou em {t:F2} s");
                last = now;
            }
        }

        [Test]
        public void BassLayerNeverLeavesDuringBattle()
        {
            _m.Set(MusicState.Intro, 0); _m.Set(MusicState.Planejamento, 0); _m.Set(MusicState.Iniciativa, 20); _m.Set(MusicState.Acoes, 22); _m.Set(MusicState.Planejamento, 30);
            for (double t = 30; t < 60; t += 0.25) Assert.GreaterOrEqual(_m.Level(0, t), 0.999f);
        }

        [Test]
        public void EndFadesToSilence()
        {
            _m.Set(MusicState.Intro, 0); _m.Set(MusicState.Acoes, 1); _m.Set(MusicState.FimDeBatalha, 5);
            Assert.Greater(_m.Level(0, 5 + _p.endFadeSeconds * 0.5), 0.3f);
            Assert.IsFalse(_m.Silent(5 + _p.endFadeSeconds * 0.5));
            Assert.IsTrue(_m.Silent(5 + _p.endFadeSeconds + 0.01));
            Assert.AreEqual(0f, _m.Level(1, 5 + _p.endFadeSeconds + 0.01), 0.001f);
        }
    }
}
