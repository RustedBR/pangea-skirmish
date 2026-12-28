using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Aperto de mão da exploração (2026-12-28, Marcus): quem interage com outro jogador estende a mão e espera; se o outro também interagir, os dois
    /// dão um passo e apertam. A pose sai dos ossos do braço direito depois da animação do corpo, e não de um clipe: assim as mãos se encontram com
    /// qualquer par dos cinco corpos, qualquer arma e qualquer distância. A arma da mão direita some enquanto isso.
    /// </summary>
    public partial class UnitModel3D
    {
        /// <summary>Segundos que a mão fica estendida à espera.</summary>
        public const float GreetHold = 10f;
        private const float GreetIn = 0.45f, GreetPump = 1.15f, GreetOut = 0.55f;
        /// <summary>Do começo do aperto até as mãos se tocarem.</summary>
        public const float ClaspAt = GreetIn;

        private UnitModel3D _greetWith; private float _greetT = -1f, _claspT = -1f, _greetW, _greetClose, _greetBack; private Vector3 _greetOffset;
        private readonly List<Renderer> _greetHidden = new List<Renderer>();
        private static readonly HumanBodyBones[][] Fingers =
        {
            new[] { HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal },
            new[] { HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal },
            new[] { HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal },
            new[] { HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal },
        };

        /// <summary>Com a mão estendida ou apertando?</summary>
        public bool Greeting => _greetT >= 0f || _claspT >= 0f;
        public bool Clasping => _claspT >= 0f;

        /// <summary>Estende a mão para o outro e espera.</summary>
        public void OfferHand(UnitModel3D other) { if (_deathT >= 0f || other == null) return; _greetWith = other; _greetT = 0f; _claspT = -1f; }

        /// <summary>Os dois aceitaram: um passo, as mãos se encontram no meio, três balanços e cada um volta ao lugar.</summary>
        public void ClaspHands(UnitModel3D other) { if (_deathT >= 0f || other == null) return; _greetWith = other; _greetT = -1f; _claspT = 0f; }

        /// <summary>Recolhe a mão (andou, agiu, cansou de esperar).</summary>
        public void DropHand() { _greetT = _claspT = -1f; }

        /// <summary>Para onde olhar durante o cumprimento, em graus; null fora dele.</summary>
        private float? GreetYaw()
        {
            if (!Greeting || _greetWith == null) return null;
            var d = _greetWith.transform.position - transform.position;
            return new Vector2(d.x, d.z).sqrMagnitude < 1e-4f ? (float?)null : Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        }

        /// <summary>Relógio do gesto e o passo na direção do outro. Antes do corpo ser posto no lugar: a caminhada enxerga o passo e mexe as pernas.</summary>
        private void GreetClock(float dt)
        {
            if (_greetWith == null && Greeting) DropHand();
            if (_deathT >= 0f) DropHand();
            if (_greetT >= 0f && (_greetT += dt) > GreetHold) DropHand();
            if (_claspT >= 0f && (_claspT += dt) > GreetIn + GreetPump) { _claspT = -1f; }
            _greetW = Mathf.MoveTowards(_greetW, Greeting ? 1f : 0f, dt / (Greeting ? 0.35f : GreetOut));
            _greetClose = Mathf.MoveTowards(_greetClose, Clasping ? 1f : 0f, dt / 0.18f * (Clasping && _claspT < GreetIn * 0.8f ? 0f : 1f));
            _greetBack = Mathf.MoveTowards(_greetBack, Clasping ? 1f : 0f, dt / (Clasping ? GreetIn : GreetOut));
            Vector3 want = Vector3.zero;
            if (_greetWith != null && _greetBack > 0f)
            {   // cada um cobre metade do que falta para os dois braços se alcançarem
                var d = _greetWith.transform.position - transform.position; d.y = 0f; float far = d.magnitude;
                float need = far - ArmReach() - _greetWith.ArmReach();
                if (need > 0f && far > 1e-3f) want = d / far * (need * 0.5f * Mathf.SmoothStep(0f, 1f, _greetBack));
            }
            _greetOffset = want;
        }

        /// <summary>Do eixo do corpo até onde a mão chega à frente, com o cotovelo ainda um pouco dobrado.</summary>
        private float ArmReach()
        {
            if (_skeleton == null) return _scale * 0.35f;
            Transform a = _skeleton.GetBoneTransform(HumanBodyBones.RightUpperArm), b = _skeleton.GetBoneTransform(HumanBodyBones.RightLowerArm), c = _skeleton.GetBoneTransform(HumanBodyBones.RightHand);
            if (a == null || b == null || c == null) return _scale * 0.35f;
            // Braço quase esticado (o cotovelo guarda uma dobra leve), descontado o quanto a mão fica abaixo do ombro: mais perto que isso os corpos se cobriam.
            float arm = (Vector3.Distance(a.position, b.position) + Vector3.Distance(b.position, c.position)) * 0.95f, drop = a.position.y - GreetHeight();
            return Mathf.Sqrt(Mathf.Max(arm * arm * 0.25f, arm * arm - drop * drop)) + arm * 0.34f;
        }

        /// <summary>Altura em que as mãos se encontram: entre a cintura e o peito, no meio dos dois corpos.</summary>
        private float GreetHeight()
        {
            var a = _skeleton != null ? _skeleton.GetBoneTransform(HumanBodyBones.RightUpperArm) : null;
            float y = a != null ? a.position.y : transform.position.y + _scale * 0.7f;
            return Mathf.Lerp(transform.position.y, y, 0.80f);
        }

        /// <summary>O braço direito por cima da pose do corpo. Roda por último no quadro.</summary>
        private void GreetPose()
        {
            GreetWeapon(_greetW > 0.25f);
            if (_greetW <= 0f || _skeleton == null) return;
            Transform B(HumanBodyBones id) => _skeleton.GetBoneTransform(id);
            Transform up = B(HumanBodyBones.RightUpperArm), low = B(HumanBodyBones.RightLowerArm), hand = B(HumanBodyBones.RightHand);
            if (up == null || low == null || hand == null) return;
            Vector3 ahead = _root.forward, right = _root.right;
            var kn = B(HumanBodyBones.RightMiddleProximal); float palm = kn != null ? Vector3.Distance(kn.position, hand.position) : _scale * 0.05f;

            // O tronco gira e se inclina, com o ombro direito à frente: é o que dá espaço entre os corpos.
            var chest = B(HumanBodyBones.UpperChest) ?? B(HumanBodyBones.Chest) ?? B(HumanBodyBones.Spine); var head = B(HumanBodyBones.Head);
            if (chest != null)
            {
                float t = Mathf.SmoothStep(0f, 1f, _greetW) * (0.45f + 0.55f * Mathf.SmoothStep(0f, 1f, _greetBack)); var look = head != null ? head.rotation : Quaternion.identity;
                chest.rotation = Quaternion.AngleAxis(-30f * t, Vector3.up) * Quaternion.AngleAxis(9f * t, right) * chest.rotation;
                if (head != null) head.rotation = Quaternion.Slerp(head.rotation, look, 0.8f);
            }

            // Onde o pulso vai: na espera, à frente do corpo; no aperto, no meio dos dois, com as palmas lado a lado.
            float arm = Vector3.Distance(up.position, low.position) + Vector3.Distance(low.position, hand.position);
            Vector3 rest = _root.position + ahead * (arm * 0.86f) + right * (arm * 0.12f); rest.y = GreetHeight() + Mathf.Sin(Time.time * 2.4f) * arm * 0.012f;
            Vector3 meet = rest;
            if (_greetWith != null)
            {
                meet = (_root.position + _greetWith._root.position) * 0.5f; meet.y = (GreetHeight() + _greetWith.GreetHeight()) * 0.5f;
                float beat = _claspT - GreetIn;
                if (beat > 0f) meet.y += Mathf.Sin(beat / GreetPump * Mathf.PI * 6f) * arm * 0.10f * Mathf.Clamp01(Mathf.Min(beat / 0.12f, (GreetPump - beat) / 0.2f));
                meet += right * (palm * 0.28f) - ahead * (palm * 0.85f);
            }
            Vector3 goal = Vector3.Lerp(rest, meet, Mathf.SmoothStep(0f, 1f, _greetBack));

            float w = Mathf.SmoothStep(0f, 1f, _greetW);
            Quaternion q0 = up.localRotation, q1 = low.localRotation, q2 = hand.localRotation;
            // Dois ossos: o cotovelo dobra para baixo e um pouco para fora.
            Vector3 s = up.position, to = goal - s; float l1 = Vector3.Distance(s, low.position), l2 = Vector3.Distance(low.position, hand.position);
            float dist = Mathf.Clamp(to.magnitude, Mathf.Abs(l1 - l2) + 1e-3f, (l1 + l2) * 0.995f); Vector3 dir = to.normalized;
            Vector3 bend = Vector3.ProjectOnPlane(Vector3.down + right * 0.35f, dir).normalized;
            float along = (l1 * l1 - l2 * l2 + dist * dist) / (2f * dist), off = Mathf.Sqrt(Mathf.Max(0f, l1 * l1 - along * along));
            Vector3 elbow = s + dir * along + bend * off, wrist = s + dir * dist;
            up.rotation = Quaternion.FromToRotation(low.position - s, elbow - s) * up.rotation;
            low.rotation = Quaternion.FromToRotation(hand.position - low.position, wrist - low.position) * low.rotation;
            // Mão: dedos para a frente, polegar para cima, palma para o lado de dentro.
            if (kn != null)
            {
                hand.rotation = Quaternion.FromToRotation(kn.position - hand.position, ahead) * hand.rotation;
                Transform idx = B(HumanBodyBones.RightIndexProximal), lit = B(HumanBodyBones.RightLittleProximal);
                if (idx != null && lit != null)
                {
                    var across = Vector3.ProjectOnPlane(idx.position - lit.position, ahead);
                    if (across.sqrMagnitude > 1e-10f) hand.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(across, Vector3.up, ahead), ahead) * hand.rotation;
                }
            }
            up.localRotation = Quaternion.Slerp(q0, up.localRotation, w); low.localRotation = Quaternion.Slerp(q1, low.localRotation, w); hand.localRotation = Quaternion.Slerp(q2, hand.localRotation, w);
            LowerGuard(w, ahead, right);
            // Dedos: abertos na espera, fechados em volta da outra mão no aperto (giram para o lado da palma).
            float curl = _greetClose;
            foreach (var f in Fingers)
            {
                Transform a = B(f[0]), b = B(f[1]), c = B(f[2]); if (a == null || b == null) continue;
                Quaternion ra = a.localRotation, rb = b.localRotation;
                Vector3 fwd = kn != null ? (kn.position - hand.position).normalized : ahead, axis = Vector3.up;
                a.rotation = Quaternion.AngleAxis(-38f * curl, axis) * Quaternion.FromToRotation(b.position - a.position, fwd) * a.rotation;
                if (c != null) b.rotation = Quaternion.AngleAxis(-85f * curl, axis) * Quaternion.FromToRotation(c.position - b.position, fwd) * b.rotation;
                a.localRotation = Quaternion.Slerp(ra, a.localRotation, w); b.localRotation = Quaternion.Slerp(rb, b.localRotation, w);
            }
        }

        /// <summary>A guarda baixa: o braço esquerdo desce ao lado do corpo, com o escudo virado para fora. Em guarda ele tampava as mãos.</summary>
        private void LowerGuard(float w, Vector3 ahead, Vector3 right)
        {
            Transform up = _skeleton.GetBoneTransform(HumanBodyBones.LeftUpperArm), low = _skeleton.GetBoneTransform(HumanBodyBones.LeftLowerArm), hand = _skeleton.GetBoneTransform(HumanBodyBones.LeftHand);
            if (up == null || low == null || hand == null) return;
            Quaternion q0 = up.localRotation, q1 = low.localRotation;
            up.rotation = Quaternion.FromToRotation(low.position - up.position, Vector3.down - right * 0.38f - ahead * 0.18f) * up.rotation;
            low.rotation = Quaternion.FromToRotation(hand.position - low.position, Vector3.down - right * 0.22f + ahead * 0.22f) * low.rotation;
            if (_offhandT != null && _hasShield)
            {   // gira o antebraço no próprio eixo até a face do escudo olhar para fora
                var axis = (hand.position - low.position).normalized; Vector3 from = Vector3.zero;
                var r = _offhandT.GetComponentInChildren<Renderer>(); if (r != null) from = Vector3.ProjectOnPlane(r.bounds.center - low.position, axis);
                if (from.sqrMagnitude > 1e-6f) low.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(from, Vector3.ProjectOnPlane(-right, axis), axis), axis) * low.rotation;
            }
            up.localRotation = Quaternion.Slerp(q0, up.localRotation, w); low.localRotation = Quaternion.Slerp(q1, low.localRotation, w);
        }

        /// <summary>A arma da mão direita some enquanto a mão está ocupada (o arco e o escudo, na esquerda, ficam).</summary>
        private void GreetWeapon(bool hide)
        {
            if (hide == (_greetHidden.Count > 0)) return;
            if (!hide) { foreach (var r in _greetHidden) if (r != null) r.enabled = true; _greetHidden.Clear(); return; }
            var hand = _skeleton != null ? _skeleton.GetBoneTransform(HumanBodyBones.RightHand) : null;
            if (hand == null || _weaponT == null || !_weaponT.IsChildOf(hand)) return;
            foreach (var r in _weaponT.GetComponentsInChildren<Renderer>()) if (r.enabled) { r.enabled = false; _greetHidden.Add(r); }
        }

        /// <summary>Onde está a mão direita (testes e o efeito do aperto).</summary>
        public Vector3 RightHandWorld { get { var h = _skeleton != null ? _skeleton.GetBoneTransform(HumanBodyBones.RightMiddleProximal) ?? _skeleton.GetBoneTransform(HumanBodyBones.RightHand) : null; return h != null ? h.position : transform.position + Vector3.up * _scale * 0.5f; } }
    }
}
