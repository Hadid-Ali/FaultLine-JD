using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FaultLine
{
    /// <summary>
    /// Studio splash shown over everything at launch: Sooqista Studios logo, wordmark and "by Jasem Dashti",
    /// then cross-faded into the menu. Art lives in Resources/splash/ (white on transparent).
    /// Tap or Android back skips it once the logo is in.
    /// </summary>
    public static class Splash
    {
        /// <summary>Same as Player Settings ▸ Splash background, so Unity's startup frame and this splash match (no flash).</summary>
        static readonly Color BgColor = new Color32(9, 16, 18, 255);

        // ---- timing (seconds) ----
        const float LogoIn = 1.0f;       // logo fades + grows in
        const float WordIn = 0.9f;       // "SOOQISTA STUDIOS" rises in, starts when the logo is half in
        const float CreditIn = 0.9f;     // "BY JASEM DASHTI" rises in, starts when the wordmark is half in
        const float Hold = 1.8f;         // everything fully visible
        const float OutroSec = 0.8f;     // fade to the menu
        const float SkippableAfter = 1.0f;

        /// <summary>Frames to wait after building the splash before the intro clock starts, so it is on screen first
        /// (the first frames after launch are slow while every screen is built).</summary>
        const int WaitFrames = 3;
        /// <summary>Longest step the intro clock takes per frame, so a slow frame can't skip part of the animation.</summary>
        const float MaxStep = 1f / 30f;

        static VisualElement view; static Action onDone; static bool leaving; static float clock;

        public static bool Active => view != null && view.panel != null && !leaving;

        /// <summary>Shows the splash on top of <paramref name="root"/>; <paramref name="done"/> runs when it starts fading out
        /// (or right away if the art is missing).</summary>
        public static void Show(VisualElement root, Action done)
        {
            var icon = Content.Tex("splash/icon"); var studios = Content.Tex("splash/studios"); var credit = Content.Tex("splash/credit");
            if (icon == null || studios == null || credit == null) { Debug.LogWarning("[Splash] art missing in Resources/splash — skipped"); done?.Invoke(); return; }

            onDone = done; leaving = false; clock = 0;
            var v = view = U.E("splash", root); U.Fill(v);
            v.style.backgroundColor = BgColor; v.style.alignItems = Align.Center; v.style.justifyContent = Justify.Center;

            // sizes in panel points (reference width 390), aspect ratios from the source art
            var logo = U.Img(icon, 176, 176 * 586f / 836f, v);
            var word = U.Img(studios, 214, 214 * 255f / 930f, v); word.style.marginTop = 30;
            var by = U.Img(credit, 200, 200 * 44f / 860f, v, new Color(1, 1, 1, .6f)); by.style.marginTop = 22;
            logo.style.opacity = 0; word.style.opacity = 0; by.style.opacity = 0;

            float wordAt = LogoIn * .5f, creditAt = wordAt + WordIn * .5f, end = creditAt + CreditIn + Hold;
            int startFrame = Time.frameCount + WaitFrames;
            App.I.Every(0f, () =>
            {
                if (view != v || leaving) return false;
                if (Time.frameCount < startFrame) return true;
                clock += Mathf.Min(Time.unscaledDeltaTime, MaxStep);
                float a = App.EaseOut(Seg(clock, 0, LogoIn)), b = App.EaseOut(Seg(clock, wordAt, WordIn)), c = App.EaseOut(Seg(clock, creditAt, CreditIn));
                logo.style.opacity = a; logo.style.scale = new Scale(Vector2.one * (.86f + .14f * a));
                word.style.opacity = b; word.style.translate = new Translate(0, 14 * (1 - b));
                by.style.opacity = c; by.style.translate = new Translate(0, 10 * (1 - c));
                if (clock >= end) { Leave(); return false; }
                return true;
            });

            v.RegisterCallback<PointerDownEvent>(e => Skip());
        }

        /// <summary>Ends the splash early (tap / Android back), but not before the logo has had time to show.</summary>
        public static void Skip()
        {
            if (!Active || clock < SkippableAfter) return;
            Leave();
        }

        static void Leave()
        {
            if (view == null || leaving) return; leaving = true;
            var v = view; var cb = onDone; onDone = null;
            v.pickingMode = PickingMode.Ignore;
            cb?.Invoke(); // reveal the menu underneath while the splash fades
            App.I.Anim(OutroSec, t => v.style.opacity = 1 - App.EaseInOut(t), () => { v.RemoveFromHierarchy(); if (view == v) view = null; });
        }

        /// <summary>0→1 progress of a segment that starts at <paramref name="from"/> and lasts <paramref name="len"/> seconds.</summary>
        static float Seg(float t, float from, float len) => Mathf.Clamp01((t - from) / len);
    }
}
