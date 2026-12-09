using GameAnalyticsSDK;
using UnityEngine;

namespace FaultLine
{
    /// <summary>
    /// Fault Line's analytics events, built on the generic core in GameAnalyticsController.cs.
    /// Call sites use these Track*/Attempt* methods only — never raw event strings — so names stay consistent.
    /// See the event legend at the bottom of this file.
    /// </summary>
    public static partial class GameAnalyticsController
    {
        const string Gold = "gold";
        const string ActiveAttemptKey = "FaultLine.GA.Attempt"; // "Mode|LevelId" of an attempt not yet closed

        // ---------------------------------------------------------------- session

        /// <summary>Call once at launch, after Init(). Also closes an attempt left open by a killed app.</summary>
        public static void TrackLaunch()
        {
            if (FirstTime("FaultLine.GA.FirstOpen")) Design("Game:FirstOpen");
            Design("Game:Start");
            RecoverAttemptFromLastSession();
        }

        /// <summary>App went to / came back from background while a puzzle was being played.</summary>
        public static void TrackAppPause(Game g, bool paused)
        {
            if (g == null || !g.gaOpen) return;
            Design((paused ? "Level:Pause:" : "Level:Resume:") + Mode(g));
        }

        public static void TrackTutorialComplete()
        {
            if (FirstTime("FaultLine.GA.Tutorial")) Design("Tutorial:Complete");
        }

        // ---------------------------------------------------------------- puzzle attempts
        // Every attempt gets exactly one progression Start and one end (Complete or Fail),
        // plus a design "Level:End:<Mode>:<Result>" whose value is the attempt length in seconds.

        public static void AttemptStart(Game g)
        {
            if (g == null) return;
            if (g.gaOpen) AttemptAbandon(g, "Restart");
            Progression(GAProgressionStatus.Start, Mode(g), LevelId(g));
            Design("Level:Start:" + Mode(g));
            g.gaOpen = true; g.gaT0 = Util.NowMs;
            PlayerPrefs.SetString(ActiveAttemptKey, Mode(g) + "|" + LevelId(g)); PlayerPrefs.Save();
        }

        /// <summary>Puzzle solved. Score = number of moves.</summary>
        public static void AttemptComplete(Game g, int moves)
        {
            if (!Close(g)) return;
            Progression(GAProgressionStatus.Complete, Mode(g), LevelId(g), null, moves);
            Design("Level:End:" + Mode(g) + ":Win", Seconds(g));
            Design("Level:Grade:" + Mode(g) + ":G" + g.Grade(), moves);
        }

        /// <summary>Real failure (expert puzzle out of moves).</summary>
        public static void AttemptFail(Game g)
        {
            if (!Close(g)) return;
            Progression(GAProgressionStatus.Fail, Mode(g), LevelId(g));
            Design("Level:End:" + Mode(g) + ":Fail", Seconds(g));
        }

        /// <summary>Player left an unfinished attempt. Reason: Quit / Restart / Switch.
        /// GA progression has no "abandon" status, so it closes as Fail; the design event tells them apart.</summary>
        public static void AttemptAbandon(Game g, string reason)
        {
            if (!Close(g)) return;
            Progression(GAProgressionStatus.Fail, Mode(g), LevelId(g));
            Design("Level:End:" + Mode(g) + ":" + reason, Seconds(g));
        }

        static bool Close(Game g)
        {
            if (g == null || !g.gaOpen) return false;
            g.gaOpen = false; PlayerPrefs.DeleteKey(ActiveAttemptKey); PlayerPrefs.Save();
            return true;
        }
        static void RecoverAttemptFromLastSession()
        {
            string s = PlayerPrefs.GetString(ActiveAttemptKey, ""); if (s.Length == 0) return;
            PlayerPrefs.DeleteKey(ActiveAttemptKey); PlayerPrefs.Save();
            var p = s.Split('|'); if (p.Length < 2) return;
            Progression(GAProgressionStatus.Fail, p[0], p[1]);
            Design("Level:End:" + p[0] + ":Closed");
        }
        static float Seconds(Game g) => Mathf.Max(0, (float)((Util.NowMs - g.gaT0) / 1000.0));

        /// <summary>Level / Expert / Daily / Challenge — progression p1 and the mode segment of design ids.</summary>
        public static string Mode(Game g) => g.kind == Kind.Daily ? "Daily" : g.kind == Kind.Challenge ? "Challenge" : g.expert ? "Expert" : "Level";
        /// <summary>Progression p2: L001… for levels/expert, the date for dailies, the picture for challenges.</summary>
        static string LevelId(Game g) => g.kind == Kind.Daily ? g.date : g.kind == Kind.Challenge ? g.Pic : "L" + (g.idx + 1).ToString("000");

        // ---------------------------------------------------------------- in-puzzle tools

        /// <summary>Source: Lesson (free tutorial hint) / Free (daily free hints) / Rewarded (after an ad).</summary>
        public static void TrackHint(Game g, string source) { if (g != null) Design("Hint:Use:" + source + ":" + Mode(g)); }
        public static void TrackPeekRefill() { Design("Peek:Refill:Rewarded"); }
        /// <summary>A peek was spent from the player's peek count (tutorial peeks are free and not counted).</summary>
        public static void TrackPeek(Game g) { if (g != null) Design("Peek:Use:" + Mode(g)); }
        public static void TrackUndo(Game g) { if (g != null) Design("Undo:Use:" + Mode(g)); }
        public static void TrackHelpOpened() { Design("Help:Open"); }

        // ---------------------------------------------------------------- rewards & gold economy
        // Resource currency "gold"; item types: Level, Streak, Album, Ad, Chest (sources) — Furniture, Room (sinks).

        public static void TrackLevelGold(Game g, int amount) { if (g != null) Resource(true, Gold, amount, "Level", Mode(g)); }
        public static void TrackGoldDoubled(int amount) { Design("Gold:Double", amount); Resource(true, Gold, amount, "Ad", "Double"); }
        public static void TrackChestClaimed(int amount) { Design("Chest:Claim", amount); Resource(true, Gold, amount, "Chest", "Daily"); }
        public static void TrackStreak(int day, int gold) { Design("Streak:Day", day); Resource(true, Gold, gold, "Streak", "Day" + day); }
        public static void TrackAlbumReward(string albumId, bool master, int gold)
        {
            Design("Album:" + (master ? "Master" : "Complete") + ":" + albumId);
            Resource(true, Gold, gold, "Album", albumId + (master ? "_master" : "_done"));
        }
        public static void TrackFurnitureBought(string id, int price) { Resource(false, Gold, price, "Furniture", id); }
        public static void TrackRoomRestored(string id, int cost) { Design("Home:Restore:" + id); Resource(false, Gold, cost, "Room", id); }

        // ---------------------------------------------------------------- challenges & settings

        public static void TrackChallengeShared(Game g) { if (g != null) Design("Challenge:Share:" + Mode(g)); }
        /// <summary>Source: Link (deep link) / Clipboard.</summary>
        public static void TrackChallengeOpened(string source) { Design("Challenge:Open:" + source); }
        public static void TrackChallengeResult(bool won) { Design("Challenge:Result:" + (won ? "Win" : "Lose")); }
        /// <summary>Settings:&lt;Name&gt;:&lt;Value&gt;, e.g. Settings:Language:En, Settings:Sound:Off.</summary>
        public static void TrackSetting(string name, string value) { Design("Settings:" + name + ":" + value); }
    }
}

/*
 * ANALYTICS EVENT LEGEND — Fault Line
 *
 * Format: design ids are Category:Action:Context[:Context], max 5 segments, each segment max 16 chars
 * (longer ones are cut). <Mode> = Level | Expert | Daily | Challenge. Keep names stable once reports exist.
 * In the Editor events are only previewed in the Console ("[GA] preview (not sent): …").
 *
 * Session
 *   Game:FirstOpen                       once per install
 *   Game:Start                           every launch
 *   Tutorial:Complete                    first clear of the last LESSON_FREE level (once per install)
 *
 * Puzzle attempts (progression + design)
 *   Progression Start/Complete/Fail      p1 = <Mode>, p2 = L001 / yyyy-mm-dd / picture; Complete score = moves
 *   Level:Start:<Mode>
 *   Level:End:<Mode>:<Result>            value = seconds. Result: Win | Fail | Quit | Restart | Switch | Closed
 *                                        (Closed = app was killed mid-puzzle, reported on next launch)
 *   Level:Grade:<Mode>:G<n>              value = moves, on Win
 *   Level:Pause:<Mode> / Level:Resume:<Mode>   app backgrounded / resumed mid-puzzle
 *
 * Tools
 *   Hint:Use:<Lesson|Free|Rewarded>:<Mode>
 *   Peek:Use:<Mode>    Peek:Refill:Rewarded    Undo:Use:<Mode>    Help:Open
 *
 * Rewards & economy (resource currency "gold")
 *   Sources: Level/<Mode>, Streak/Day<n>, Album/<id>_done|_master, Ad/Double, Chest/Daily
 *   Sinks:   Furniture/<id>, Room/<id>
 *   Design:  Gold:Double (value gold), Chest:Claim (value gold), Streak:Day (value day),
 *            Album:Complete|Master:<id>, Home:Restore:<roomId>
 *
 * Challenges & settings
 *   Challenge:Share:<Mode>   Challenge:Open:<Link|Clipboard>   Challenge:Result:<Win|Lose>
 *   Settings:<Language|Theme|Sound|Haptics|Comfort>:<value>
 *
 * Ads (typed GA ad events, sdk "AdMob")
 *   Rewarded:     Loaded, Show, Clicked, RewardReceived, FailedShow — placements Hint | Peek | Double | Chest
 *   Interstitial: Loaded, Show, Clicked, FailedShow — placement NextLevel
 *   Banner:       Loaded, Show (each recorded impression, incl. auto-refresh), Clicked,
 *                 FailedShow (load failed; reason NoFill | Offline | InvalidRequest | InternalError)
 *                 — placements MainMenu | LevelsList, real device only
 */
