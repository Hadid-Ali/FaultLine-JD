using System.Collections.Generic;
using System.Text;
using GameAnalyticsSDK;
using UnityEngine;

namespace FaultLine
{
    /// <summary>
    /// Generic GameAnalytics core: initialization, validated event submission, Editor previews and logging.
    /// Nothing in this file knows about Fault Line — it can be copied to another project as-is (change the namespace).
    /// Game-specific events live in GameAnalyticsEvents.cs (the other half of this partial class).
    ///
    /// Setup: Window ▸ GameAnalytics ▸ Select Settings creates Assets/Resources/GameAnalytics/Settings.asset;
    /// add the platform's game key + secret there, and declare resource currencies / item types used below.
    /// Without that asset the SDK is not initialized and every event is only logged, never sent.
    /// </summary>
    public static partial class GameAnalyticsController
    {
        /// <summary>Design-event IDs: at most 5 colon-separated segments, each kept to 16 characters.</summary>
        public const int MaxSegments = 5, MaxSegmentLength = 16;
        /// <summary>Progression / resource / ad string fields are allowed up to 64 characters.</summary>
        const int MaxFieldLength = 64;
        const string AdSdkName = "AdMob";

        /// <summary>True once GameAnalytics.Initialize() succeeded.</summary>
        public static bool Ready { get; private set; }
        /// <summary>Log every event (Editor + development builds by default).</summary>
        public static bool LogEvents = Application.isEditor || Debug.isDebugBuild;
        /// <summary>In the Editor events are only previewed in the Console; set true to really send them.</summary>
        public static bool SendInEditor = false;

        static bool initTried;

        /// <summary>Creates the SDK GameObject and initializes it. Safe to call more than once.</summary>
        public static void Init()
        {
            if (initTried) return; initTried = true;
            if (Resources.Load("GameAnalytics/Settings") == null)
            {
                Debug.LogWarning("[GA] Settings not found (Window ▸ GameAnalytics ▸ Select Settings). Events will only be logged.");
                return;
            }
            if (Object.FindAnyObjectByType<GameAnalytics>() == null)
                new GameObject("GameAnalytics").AddComponent<GameAnalytics>(); // its Awake calls DontDestroyOnLoad
            try { GameAnalytics.Initialize(); Ready = true; }
            catch (System.Exception e) { Debug.LogWarning("[GA] init failed: " + e.Message); }
        }

        // ---------------------------------------------------------------- design

        /// <summary>Design event "Category:Action:Context…". Invalid characters are stripped and long segments cut to 16.</summary>
        public static void Design(string eventId, float? value = null, IDictionary<string, object> fields = null)
        {
            string id = DesignId(eventId); if (id == null) return;
            if (!CanSend("Design " + id + (value.HasValue ? " = " + value.Value : ""))) return;
            if (value.HasValue && fields != null) GameAnalytics.NewDesignEvent(id, value.Value, fields);
            else if (value.HasValue) GameAnalytics.NewDesignEvent(id, value.Value);
            else if (fields != null) GameAnalytics.NewDesignEvent(id, fields);
            else GameAnalytics.NewDesignEvent(id);
        }

        // ---------------------------------------------------------------- progression

        public static void Progression(GAProgressionStatus status, string p1, string p2 = null, string p3 = null, int? score = null)
        {
            if (string.IsNullOrEmpty(p1)) return;
            p1 = Field(p1); p2 = string.IsNullOrEmpty(p2) ? null : Field(p2); p3 = p2 == null || string.IsNullOrEmpty(p3) ? null : Field(p3);
            if (!CanSend("Progression " + status + " " + p1 + (p2 != null ? ":" + p2 : "") + (p3 != null ? ":" + p3 : "") + (score.HasValue ? " score=" + score : ""))) return;
            if (score.HasValue)
            {
                if (p3 != null) GameAnalytics.NewProgressionEvent(status, p1, p2, p3, score.Value);
                else if (p2 != null) GameAnalytics.NewProgressionEvent(status, p1, p2, score.Value);
                else GameAnalytics.NewProgressionEvent(status, p1, score.Value);
            }
            else
            {
                if (p3 != null) GameAnalytics.NewProgressionEvent(status, p1, p2, p3);
                else if (p2 != null) GameAnalytics.NewProgressionEvent(status, p1, p2);
                else GameAnalytics.NewProgressionEvent(status, p1);
            }
        }

        // ---------------------------------------------------------------- resources (virtual currency)

        /// <summary>Currency and item type must be declared in the GA Settings asset or GA drops the event.</summary>
        public static void Resource(bool source, string currency, int amount, string itemType, string itemId)
        {
            if (amount <= 0) return;
            var flow = source ? GAResourceFlowType.Source : GAResourceFlowType.Sink;
            itemType = Field(itemType); itemId = Field(itemId);
            if (!CanSend("Resource " + flow + " " + amount + " " + currency + " " + itemType + ":" + itemId)) return;
            GameAnalytics.NewResourceEvent(flow, currency, amount, itemType, itemId);
        }

        // ---------------------------------------------------------------- ads

        public static void Ad(GAAdAction action, GAAdType type, string placement)
        {
            placement = Field(string.IsNullOrEmpty(placement) ? "Unknown" : placement);
            if (!CanSend("Ad " + action + " " + type + " @" + placement)) return;
            GameAnalytics.NewAdEvent(action, type, AdSdkName, placement);
        }
        public static void AdFailed(GAAdType type, string placement, GAAdError reason)
        {
            placement = Field(string.IsNullOrEmpty(placement) ? "Unknown" : placement);
            if (!CanSend("Ad FailedShow " + type + " @" + placement + " (" + reason + ")")) return;
            GameAnalytics.NewAdEvent(GAAdAction.FailedShow, type, AdSdkName, placement, reason);
        }

        // ---------------------------------------------------------------- business (real-money IAP)

        /// <summary>Real-money purchase. <paramref name="amountMinor"/> is in cents (minor units).</summary>
        public static void Business(string isoCurrency, int amountMinor, string itemType, string itemId, string cartType = "Shop")
        {
            if (amountMinor <= 0 || string.IsNullOrEmpty(isoCurrency)) return;
            if (!CanSend("Business " + amountMinor + " " + isoCurrency + " " + itemType + ":" + itemId)) return;
            GameAnalytics.NewBusinessEvent(isoCurrency, amountMinor, Field(itemType), Field(itemId), Field(cartType));
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>Editor → Console preview only (unless <see cref="SendInEditor"/>); not initialized → logged, not sent.</summary>
        static bool CanSend(string description)
        {
            if (Application.isEditor && !SendInEditor) { Log("preview (not sent): " + description); return false; }
            if (!Ready) { Log("not sent, SDK not initialized: " + description); return false; }
            Log(description); return true;
        }
        static void Log(string msg) { if (LogEvents) Debug.Log("[GA] " + msg); }

        /// <summary>Cleans each segment, cuts it to 16 chars and keeps at most 5 segments. Null if nothing valid remains.</summary>
        static string DesignId(string eventId)
        {
            if (string.IsNullOrEmpty(eventId)) return null;
            var parts = eventId.Split(':'); int n = Mathf.Min(parts.Length, MaxSegments);
            if (parts.Length > MaxSegments) Debug.LogWarning("[GA] design id has more than " + MaxSegments + " segments, extra dropped: " + eventId);
            var b = new StringBuilder();
            for (int i = 0; i < n; i++) { if (i > 0) b.Append(':'); b.Append(Clean(parts[i], MaxSegmentLength)); }
            return b.ToString();
        }
        static string Field(string s) => Clean(s ?? "", MaxFieldLength);

        /// <summary>Keeps only characters GameAnalytics accepts: [A-Za-z0-9 -_.()!?].</summary>
        public static string Clean(string s, int max = MaxSegmentLength)
        {
            var b = new StringBuilder(s.Length);
            foreach (char c in s)
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || " -_.()!?".IndexOf(c) >= 0) b.Append(c);
            if (b.Length == 0) b.Append("Unknown");
            return b.Length > max ? b.ToString(0, max) : b.ToString();
        }

        /// <summary>PlayerPrefs flag that returns true only the first time it is asked (per install).</summary>
        static bool FirstTime(string key)
        {
            if (PlayerPrefs.GetInt(key, 0) == 1) return false;
            PlayerPrefs.SetInt(key, 1); PlayerPrefs.Save(); return true;
        }
    }
}
