using System;
using UnityEngine;
using UnityEngine.UIElements;
using GameAnalyticsSDK;
#if FAULTLINE_ADMOB && !UNITY_EDITOR
using GoogleMobileAds.Api;
#endif

namespace FaultLine
{
    public enum BannerPosition { Top, Bottom }

    /// <summary>
    /// Google AdMob ads: banner, interstitial, rewarded.
    /// Real ads need the FAULTLINE_ADMOB define (set by Fault Line ▸ 1 - Set up project when the
    /// Google Mobile Ads plugin is installed) and only run on device; in the Editor (or without the
    /// define) a built-in mock is shown so the game is fully playable.
    /// </summary>
    public static class AdsController
    {
        /// <summary>Mock full-screen ad (kind, onDone, msg, got, no) — set by App.</summary>
        public static Action<string, Action, string, string, string> MockShow;

        public static bool BannerVisible { get; private set; }
        static BannerPosition bannerPos = BannerPosition.Bottom;
        static bool AdsRemoved => Save.B("adsRemoved");

        /// <summary>Standard phone banner height (50dp) converted to UI Toolkit panel units.</summary>
        public static float BannerHeight
        {
            get
            {
                float dpi = Screen.dpi > 0 ? Screen.dpi : 160f;
                float px = 50f * dpi / 160f;
                var root = App.I != null ? App.I.root : null;
                float k = root != null && root.layout.height > 10 ? root.layout.height / Screen.height : 1f;
                return px * k;
            }
        }

        /// <summary>Banner placements — each has its own AdMob unit (see Config).</summary>
        public const string BannerMainMenu = "MainMenu", BannerLevelsList = "LevelsList";
        static string bannerPlace = BannerMainMenu;

        public static void ShowBanner(BannerPosition pos = BannerPosition.Bottom, string placement = BannerMainMenu)
        {
            if (AdsRemoved) { HideBanner(); return; }
            bannerPos = pos; bannerPlace = placement; BannerVisible = true; PlatformShowBanner();
        }

        public static void HideBanner()
        {
            if (!BannerVisible) return;
            BannerVisible = false; PlatformHideBanner();
        }

        /// <summary>Shows the banner for a screen and pads the screen so content isn't hidden under it.</summary>
        public static void ShowBannerOn(VisualElement screenRoot, BannerPosition pos = BannerPosition.Bottom, string placement = BannerMainMenu)
        {
            ShowBanner(pos, placement); Reserve(screenRoot);
            // panel layout isn't known on the very first frame — re-measure shortly after
            App.I.Delay(.1f, () => { if (!BannerVisible) return; Reserve(screenRoot); RefreshMock(); });
        }
        public static void HideBannerOn(VisualElement screenRoot)
        {
            HideBanner(); if (screenRoot == null) return;
            var b = BasePad(screenRoot); screenRoot.style.paddingTop = b.x; screenRoot.style.paddingBottom = b.y;
        }
        // a screen's own top/bottom padding, remembered so banner space is added to it instead of replacing it
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<VisualElement, object> basePads = new System.Runtime.CompilerServices.ConditionalWeakTable<VisualElement, object>();
        static Vector2 BasePad(VisualElement r)
        {
            if (basePads.TryGetValue(r, out var o)) return (Vector2)o;
            var v = new Vector2(r.style.paddingTop.value.value, r.style.paddingBottom.value.value); basePads.Add(r, v); return v;
        }
        static void Reserve(VisualElement r)
        {
            if (r == null) return; float h = BannerVisible ? BannerHeight : 0; var b = BasePad(r);
            r.style.paddingBottom = b.y + (bannerPos == BannerPosition.Bottom ? h : 0);
            r.style.paddingTop = b.x + (bannerPos == BannerPosition.Top ? h : 0);
        }

        /// <summary>Shows an interstitial if one is ready. <paramref name="onDone"/> always runs afterwards.
        /// <paramref name="placement"/> is the analytics placement name.</summary>
        public static void ShowInterstitial(Action onDone, string placement = "Interstitial")
        {
            placeI = placement;
            PlatformInterstitial(onDone ?? (() => { }));
        }

        /// <summary>Shows a rewarded ad. <paramref name="onRewarded"/> runs only if the reward was earned.
        /// <paramref name="placement"/> is the analytics placement name (hint, peek, double, chest…).</summary>
        public static void ShowRewarded(Action onRewarded, string msg = null, string got = null, string no = null, string placement = "Rewarded")
        {
            placeR = placement;
            PlatformRewarded(() =>
            {
                GameAnalyticsController.Ad(GAAdAction.RewardReceived, GAAdType.RewardedVideo, placement);
                onRewarded?.Invoke();
            }, msg, got, no);
        }
        static string placeR = "Rewarded", placeI = "Interstitial";

        static void NotReadyToast() { App.I.Toast(Save.Ar ? "الإعلان غير جاهز بعد، حاول بعد لحظات" : "Ad not ready yet, try again in a moment"); }
        static void MarkReward() { Save.D["lastReward"] = (double)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); Save.Persist(); }

#if FAULTLINE_ADMOB && !UNITY_EDITOR
        static string IId => Config.AdMobInterstitialAndroid;
        static string BannerUnit(string placement) => placement == BannerLevelsList ? Config.AdMobBannerLevelsList : Config.AdMobBannerMainMenu;
        public static bool Live => true;
        static bool sdkReady;
        static InterstitialAd inter;
        static int retryI; static bool loadingI;

        public static void Init()
        {
            // our callbacks touch UI Toolkit and App.I timers — they must run on the main thread
            MobileAds.RaiseAdEventsOnUnityMainThread = true;
            MobileAds.Initialize(status =>
            {
                sdkReady = true; LoadAllR(); LoadI();
                if (BannerVisible) PlatformShowBanner();
            });
        }

        // ---- rewarded: one AdMob unit per placement, each preloaded ----
        // Placement names must match the ShowRewarded(..., placement) call sites.
        class RSlot { public string placement, unit; public RewardedAd ad; public bool loading; public int retry; }
        static readonly RSlot[] rSlots =
        {
            new RSlot { placement = "Hint",   unit = Config.AdMobRewardedHint },
            new RSlot { placement = "Peek",   unit = Config.AdMobRewardedPeek },
            new RSlot { placement = "Double", unit = Config.AdMobRewardedDoubleGold },
            new RSlot { placement = "Chest",  unit = Config.AdMobRewardedChest },
        };
        static Action pendingReward; static bool rewardEarned;

        static bool Ready(RSlot s) => s.ad != null && s.ad.CanShowAd();
        static RSlot SlotFor(string placement) { foreach (var s in rSlots) if (s.placement == placement) return s; return rSlots[0]; }
        static void LoadAllR() { foreach (var s in rSlots) LoadR(s); }

        static void LoadR(RSlot s)
        {
            if (s.loading || Ready(s)) return;
            s.loading = true;
            RewardedAd.Load(s.unit, new AdRequest(), (ad, err) =>
            {
                s.loading = false;
                if (err != null || ad == null)
                {
                    Debug.LogWarning("[Ads] rewarded (" + s.placement + ") load failed: " + err);
                    s.retry++; App.I.Delay((float)Math.Pow(2, Math.Min(6, s.retry)), () => LoadR(s)); return;
                }
                s.retry = 0; s.ad = ad; GameAnalyticsController.Ad(GAAdAction.Loaded, GAAdType.RewardedVideo, s.placement);
                ad.OnAdClicked += () => GameAnalyticsController.Ad(GAAdAction.Clicked, GAAdType.RewardedVideo, placeR);
                ad.OnAdFullScreenContentFailed += e =>
                {
                    Debug.LogWarning("[Ads] rewarded (" + s.placement + ") show failed: " + e);
                    GameAnalyticsController.AdFailed(GAAdType.RewardedVideo, placeR, GAAdError.InternalError);
                    pendingReward = null; DropR(s, ad); LoadR(s);
                };
                ad.OnAdFullScreenContentClosed += () =>
                {
                    DropR(s, ad); LoadR(s);
                    var cb = pendingReward; pendingReward = null;
                    if (rewardEarned && cb != null) App.I.Delay(.05f, () => { Sfx.Reward(); Haptics.Do("win"); cb(); });
                    rewardEarned = false;
                };
            });
        }
        static void DropR(RSlot s, RewardedAd ad) { if (ReferenceEquals(s.ad, ad)) s.ad = null; ad.Destroy(); }

        // ---- interstitial ----
        static Action pendingInter;
        static void LoadI()
        {
            if (loadingI || (inter != null && inter.CanShowAd())) return;
            loadingI = true;
            InterstitialAd.Load(IId, new AdRequest(), (ad, err) =>
            {
                loadingI = false;
                if (err != null || ad == null)
                {
                    Debug.LogWarning("[Ads] interstitial load failed: " + err);
                    retryI++; App.I.Delay((float)Math.Pow(2, Math.Min(6, retryI)), LoadI); return;
                }
                retryI = 0; inter = ad; GameAnalyticsController.Ad(GAAdAction.Loaded, GAAdType.Interstitial, "Interstitial");
                ad.OnAdClicked += () => GameAnalyticsController.Ad(GAAdAction.Clicked, GAAdType.Interstitial, placeI);
                ad.OnAdFullScreenContentFailed += e =>
                {
                    Debug.LogWarning("[Ads] interstitial show failed: " + e);
                    GameAnalyticsController.AdFailed(GAAdType.Interstitial, placeI, GAAdError.InternalError);
                    DropI(ad); LoadI(); var cb = pendingInter; pendingInter = null; cb?.Invoke();
                };
                ad.OnAdFullScreenContentClosed += () =>
                {
                    DropI(ad); LoadI(); var cb = pendingInter; pendingInter = null; App.I.Delay(.05f, () => cb?.Invoke());
                };
            });
        }
        static void DropI(InterstitialAd ad) { if (ReferenceEquals(inter, ad)) inter = null; ad.Destroy(); }

        // ---- banner: one AdMob unit per screen, each view kept so switching screens doesn't reload ----
        class BSlot { public BannerView view; public BannerPosition pos; }
        static readonly System.Collections.Generic.Dictionary<string, BSlot> banners = new System.Collections.Generic.Dictionary<string, BSlot>();
        static AdPosition AdPos(BannerPosition p) { return p == BannerPosition.Top ? AdPosition.Top : AdPosition.Bottom; }

        static void PlatformShowBanner()
        {
            if (!sdkReady) return; // shown once the SDK finishes initializing
            foreach (var kv in banners) if (kv.Key != bannerPlace) kv.Value.view.Hide();
            banners.TryGetValue(bannerPlace, out var b);
            if (b != null && b.pos != bannerPos) { b.view.Destroy(); banners.Remove(bannerPlace); b = null; }
            if (b == null)
            {
                string place = bannerPlace;
                var view = new BannerView(BannerUnit(place), AdSize.Banner, AdPos(bannerPos));
                b = new BSlot { view = view, pos = bannerPos }; banners[place] = b;
                view.OnBannerAdLoaded += () => { GameAnalyticsController.Ad(GAAdAction.Loaded, GAAdType.Banner, place); if (!BannerVisible || bannerPlace != place) view.Hide(); };
                view.OnBannerAdLoadFailed += e =>
                {
                    Debug.LogWarning("[Ads] banner (" + place + ") load failed: " + e);
                    GameAnalyticsController.AdFailed(GAAdType.Banner, place, LoadErrorReason(e));
                };
                // one Show per impression the SDK records (a visible banner counts again on each auto-refresh)
                view.OnAdImpressionRecorded += () => GameAnalyticsController.Ad(GAAdAction.Show, GAAdType.Banner, place);
                view.OnAdClicked += () => GameAnalyticsController.Ad(GAAdAction.Clicked, GAAdType.Banner, place);
                view.LoadAd(new AdRequest());
            }
            b.view.Show();
        }
        static void PlatformHideBanner() { foreach (var b in banners.Values) b.view.Hide(); }
        /// <summary>AdMob load error code → GA reason (0 internal, 1 invalid request, 2 network, 3 no fill).</summary>
        static GAAdError LoadErrorReason(LoadAdError e)
        {
            switch (e != null ? e.GetCode() : -1)
            {
                case 0: return GAAdError.InternalError;
                case 1: return GAAdError.InvalidRequest;
                case 2: return GAAdError.Offline;
                case 3: return GAAdError.NoFill;
                default: return GAAdError.Unknown;
            }
        }
        static void RefreshMock() { }

        static void PlatformInterstitial(Action onDone)
        {
            if (sdkReady && inter != null && inter.CanShowAd()) { pendingInter = onDone; inter.Show(); GameAnalyticsController.Ad(GAAdAction.Show, GAAdType.Interstitial, placeI); }
            else { GameAnalyticsController.AdFailed(GAAdType.Interstitial, placeI, GAAdError.NoFill); onDone(); if (sdkReady) LoadI(); }
        }
        static void PlatformRewarded(Action onRewarded, string msg, string got, string no)
        {
            // this placement's own unit; if it has no ad yet, borrow any other loaded rewarded ad so the player isn't blocked
            var s = SlotFor(placeR);
            if (!Ready(s)) s = Array.Find(rSlots, Ready) ?? s;
            if (sdkReady && Ready(s))
            {
                pendingReward = onRewarded; rewardEarned = false; MarkReward();
                s.ad.Show(reward => rewardEarned = true);
                GameAnalyticsController.Ad(GAAdAction.Show, GAAdType.RewardedVideo, placeR);
            }
            else { GameAnalyticsController.AdFailed(GAAdType.RewardedVideo, placeR, GAAdError.NoFill); NotReadyToast(); if (sdkReady) LoadAllR(); }
        }
#else
        public static bool Live => false;
        static VisualElement mockBanner;

        public static void Init() { }

        static void PlatformShowBanner()
        {
            var layer = App.I != null ? App.I.flyLayer : null; if (layer == null) return;
            if (mockBanner == null || mockBanner.parent != layer)
            {
                mockBanner = U.E("mock-banner", layer); mockBanner.pickingMode = PickingMode.Ignore;
                mockBanner.style.position = Position.Absolute; mockBanner.style.left = 0; mockBanner.style.right = 0;
                mockBanner.style.alignItems = Align.Center; mockBanner.style.justifyContent = Justify.Center;
                mockBanner.style.backgroundColor = new Color(.04f, .07f, .08f, .95f);
                U.L(Content.T("adLabel"), 11, U.Muted, U.Semi, mockBanner);
            }
            float h = BannerHeight; mockBanner.style.height = h; mockBanner.style.position = Position.Absolute;
            if (bannerPos == BannerPosition.Top) { mockBanner.style.top = new Length(0); mockBanner.style.bottom = StyleKeyword.Null; }
            else { float sb = App.I.SafeBottom; mockBanner.style.bottom = new Length(float.IsNaN(sb) ? 0 : sb); mockBanner.style.top = StyleKeyword.Null; }
            mockBanner.style.display = DisplayStyle.Flex; mockBanner.BringToFront();
        }
        static void PlatformHideBanner() { if (mockBanner != null) mockBanner.style.display = DisplayStyle.None; }
        static void RefreshMock() { if (BannerVisible) PlatformShowBanner(); }

        static void PlatformInterstitial(Action onDone)
        {
            if (MockShow != null) { GameAnalyticsController.Ad(GAAdAction.Show, GAAdType.Interstitial, placeI); MockShow("interstitial", onDone, null, null, null); }
            else { GameAnalyticsController.AdFailed(GAAdType.Interstitial, placeI, GAAdError.NoFill); onDone(); }
        }
        static void PlatformRewarded(Action onRewarded, string msg, string got, string no)
        {
            if (MockShow != null) { GameAnalyticsController.Ad(GAAdAction.Show, GAAdType.RewardedVideo, placeR); MockShow("rewarded", onRewarded, msg, got, no); }
            else { GameAnalyticsController.AdFailed(GAAdType.RewardedVideo, placeR, GAAdError.NoFill); NotReadyToast(); }
        }
#endif
    }
}
