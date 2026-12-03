using NUnit.Framework;
using PangeaSkirmish;

namespace PangeaSkirmish.Tests
{
    /// <summary>
    /// 2026-12-02: garante que os símbolos usados nos textos de batalha continuam sendo trocados
    /// por &lt;sprite&gt;. Se um emoji novo entrar sem mapa, o TMP volta a emitir
    /// "No suitable font asset found for emoji support" a cada render.
    /// </summary>
    public class TextIconsTests
    {
        [Test]
        public void Apply_TrocaEmojiPorSprite()
        {
            Assert.AreEqual("<sprite name=\"burn\">", TextIcons.Apply("🔥"));
            Assert.AreEqual("<sprite name=\"burn\">", TextIcons.Apply("🌋"));
            Assert.AreEqual("<sprite name=\"def\">", TextIcons.Apply("🛡"));
            Assert.AreEqual("<sprite name=\"stamina\">", TextIcons.Apply("⚡"));
        }

        [Test]
        public void Apply_PreservaTagsEColor()
        {
            string s = "<color=#e8743b>🔥 Fogo</color>";
            Assert.AreEqual("<color=#e8743b><sprite name=\"burn\"> Fogo</color>", TextIcons.Apply(s));
        }

        [Test]
        public void Apply_TextoSemSimboloVoltaIgual()
        {
            string s = "Personagem 1 atacou Fera Grande 2";
            Assert.AreSame(s, TextIcons.Apply(s));
        }

        [Test]
        public void Apply_EIdempotente()
        {
            string once = TextIcons.Apply("🔥 e ⚡ <sprite name=\"star\">");
            Assert.AreEqual(once, TextIcons.Apply(once));
        }

        [Test]
        public void TodosOsEmojisDosTextosDeBatalhaTemMapa()
        {
            // Emojis que aparecem em strings de jogo (RoundManager/SpellResolver/BattleHUD).
            // Strings, não chars: emoji fora do BMP é par surrogate e precisa ser avaliado inteiro.
            foreach (var sym in new[] { "🔥", "🌋", "🛡", "⚡", "💨", "☀", "⬢", "✦", "❂" })
                Assert.AreNotEqual(sym, TextIcons.Apply(sym), $"símbolo sem mapa: {sym}");
        }
    }
}
