using System;
using VRageMath;

namespace LcdMod.Client.Games.EightBallPool
{
    /// <summary>How the balls look: numbered pool balls, or plain unnumbered reds, yellows and a black.</summary>
    internal enum PoolBallStyle
    {
        Numbered,
        RedYellow,
        /// <summary>Snooker reds and the six colours, unnumbered.</summary>
        Snooker
    }

    /// <summary>How object balls split into the two players' groups.</summary>
    internal enum PoolGrouping
    {
        /// <summary>No groups: every ball counts for whoever pockets it.</summary>
        None,
        /// <summary>Solids 1-7 against stripes 9-15.</summary>
        SolidsStripes,
        /// <summary>Odd numbers against even ones; the 1 is left out so each side has seven and the rack stays symmetrical.</summary>
        EvenOdd
    }

    /// <summary>
    /// The rules that differ between the pool variants the game can play. Everything else (the table, what counts
    /// as a foul) is shared.
    /// </summary>
    internal sealed class PoolRules
    {
        public const int GROUP_OPEN = 0;
        public const int GROUP_FIRST = 1;
        public const int GROUP_SECOND = 2;

        /// <summary>
        /// Brazilian 8-ball: a foul hands the opponent their lowest remaining group ball, and wins the game for an
        /// opponent with none left (one already on the 8). The cue ball goes back inside the D after a scratch.
        /// </summary>
        public static readonly PoolRules BrazilianEightBall = new PoolRules(0, "EightBallPool_RulesBrazilianEightBall")
        {
            Grouping = PoolGrouping.SolidsStripes,
            EightIsFinal = true,
            FoulAwardsBall = true
        };

        /// <summary>International 8-ball: any foul gives the opponent the cue ball in hand, anywhere on the table.</summary>
        public static readonly PoolRules International = new PoolRules(1, "EightBallPool_RulesInternational")
        {
            Grouping = PoolGrouping.SolidsStripes,
            EightIsFinal = true,
            BallInHandAnywhere = true,
            WpaOpenTable = true,
            OpponentBallsLegal = true,
            RailAfterContact = true
        };

        /// <summary>British pool (blackball): international rules with reds and yellows for the groups and the black for the 8.</summary>
        public static readonly PoolRules BritishPool = new PoolRules(2, "EightBallPool_RulesBritishPool")
        {
            Grouping = PoolGrouping.SolidsStripes,
            EightIsFinal = true,
            BallInHandAnywhere = true,
            WpaOpenTable = true,
            OpponentBallsLegal = true,
            RailAfterContact = true,
            BallStyle = PoolBallStyle.RedYellow
        };

        /// <summary>
        /// No groups: every ball, the 8 included, counts for whoever pockets it, and the most balls wins once the table
        /// is cleared. A foul gives the opponent the cue ball in hand, anywhere.
        /// </summary>
        public static readonly PoolRules Straight = new PoolRules(3, "EightBallPool_RulesStraight")
        {
            Grouping = PoolGrouping.None,
            BallInHandAnywhere = true
        };

        /// <summary>
        /// Odds against evens, without the 1: the first ball pocketed decides who has which, and clearing all seven
        /// wins (the 8 is an ordinary even ball). A foul gives the opponent the cue ball in hand, anywhere.
        /// </summary>
        public static readonly PoolRules EvenOdd = new PoolRules(4, "EightBallPool_RulesEvenOdd")
        {
            Grouping = PoolGrouping.EvenOdd,
            BallInHandAnywhere = true
        };

        /// <summary>
        /// Six-red snooker: points instead of groups, a red then a colour while reds remain (colours come back), then
        /// the colours in order; fouls give the opponent at least 4. The cue ball in hand goes in the D.
        /// </summary>
        public static readonly PoolRules SixRedSnooker = new PoolRules(5, "EightBallPool_RulesSixRedSnooker")
        {
            Grouping = PoolGrouping.None,
            IsSnooker = true,
            SnookerReds = 6,
            BallStyle = PoolBallStyle.Snooker
        };

        /// <summary>
        /// Brazilian sinuca: snooker balls with a single red, beside the pink. Each turn the shooter calls a ball: the
        /// lowest one on the table is a free shot (potted, it stays down and earns a second free shot at any ball),
        /// any other a penalty shot (potted, it is re-spotted and a free shot must follow; missed, the opponent gets 7).
        /// </summary>
        public static readonly PoolRules BrazilianSinuca = new PoolRules(6, "EightBallPool_RulesBrazilianSinuca")
        {
            Grouping = PoolGrouping.None,
            IsSnooker = true,
            IsSinuca = true,
            SnookerReds = 1,
            BallStyle = PoolBallStyle.Snooker
        };

        static readonly PoolRules[] All = { BrazilianEightBall, International, BritishPool, Straight, EvenOdd, SixRedSnooker, BrazilianSinuca };

        /// <summary>Every ruleset, in menu order.</summary>
        public static System.Collections.Generic.IReadOnlyList<PoolRules> AllRules => All;

        static readonly Color CueWhite = new Color(245, 245, 235);
        static readonly Color Red = new Color(196, 28, 32);
        static readonly Color Yellow = new Color(242, 196, 24);
        static readonly Color Black = new Color(16, 16, 16);
        static readonly Color[] SnookerColours =
        {
            new Color(242, 196, 24), new Color(24, 128, 56), new Color(112, 64, 32),
            new Color(28, 72, 196), new Color(236, 124, 164), Black
        };

        PoolRules(int id, string nameKey)
        {
            Id = id;
            NameKey = nameKey;
        }

        /// <summary>Persisted in the game's save; never reuse an id.</summary>
        public int Id { get; }

        /// <summary>Localization key of the ruleset's name, without the mod prefix.</summary>
        public string NameKey { get; }

        public PoolGrouping Grouping { get; private set; }

        /// <summary>Players take a group of balls; otherwise every ball counts for its shooter.</summary>
        public bool UsesGroups => Grouping != PoolGrouping.None;

        /// <summary>
        /// The 8 belongs to nobody and ends the game: pocketed by a player who had cleared their group it wins,
        /// otherwise it loses. Without it, clearing your group wins.
        /// </summary>
        public bool EightIsFinal { get; private set; }

        /// <summary>
        /// A foul awards the opponent a ball (and loses to an opponent on the 8); otherwise it gives them the cue
        /// ball in hand.
        /// </summary>
        public bool FoulAwardsBall { get; private set; }

        /// <summary>The cue ball in hand may go anywhere on the table, not only inside the D.</summary>
        public bool BallInHandAnywhere { get; private set; }

        /// <summary>
        /// The table stays open after the break and after a foul: only a legal pot on a later shot sets the groups.
        /// An 8 pocketed on the break is re-spotted instead of ending the game.
        /// </summary>
        public bool WpaOpenTable { get; private set; }

        /// <summary>Pocketing an opponent's ball after a legal first hit is no foul (it still counts for them).</summary>
        public bool OpponentBallsLegal { get; private set; }

        /// <summary>After the cue ball hits a ball, a ball must be pocketed or some ball must reach a cushion.</summary>
        public bool RailAfterContact { get; private set; }

        public PoolBallStyle BallStyle { get; private set; }

        /// <summary>Scored snooker, played by its own rules instead of the pool ones.</summary>
        public bool IsSnooker { get; private set; }

        /// <summary>Snooker scored by called free and penalty shots (Brazilian sinuca) instead of red-colour breaks.</summary>
        public bool IsSinuca { get; private set; }

        /// <summary>How many of the red slots (1-6) a snooker ruleset racks.</summary>
        public int SnookerReds { get; private set; }

        /// <summary>Whether object ball <paramref name="number"/> is racked at all.</summary>
        public bool HasBall(int number)
        {
            if (IsSnooker) return number <= 12 && (number >= 7 || number <= SnookerReds);
            return Grouping != PoolGrouping.EvenOdd || number != 1;
        }

        /// <summary><see cref="GROUP_FIRST"/>, <see cref="GROUP_SECOND"/>, or <see cref="GROUP_OPEN"/> for balls outside both.</summary>
        public int GroupOf(int number)
        {
            if (number <= 0 || !HasBall(number)) return GROUP_OPEN;
            switch (Grouping)
            {
                case PoolGrouping.SolidsStripes:
                    if (number <= 7) return GROUP_FIRST;
                    return number >= 9 ? GROUP_SECOND : GROUP_OPEN;
                case PoolGrouping.EvenOdd:
                    return number % 2 == 1 ? GROUP_FIRST : GROUP_SECOND;
                default:
                    return GROUP_OPEN;
            }
        }

        /// <summary>
        /// The flat colour ball <paramref name="number"/> is painted in, for unnumbered styles; null where the ball is
        /// painted from the numbered atlas.
        /// </summary>
        public Color? PlainColor(int number)
        {
            return PlainColor(BallStyle, number);
        }

        public static Color? PlainColor(PoolBallStyle style, int number)
        {
            if (style == PoolBallStyle.Numbered) return null;
            if (number <= 0) return CueWhite;
            if (style == PoolBallStyle.Snooker)
                return number < 7 ? Red : SnookerColours[Math.Min(number - 7, SnookerColours.Length - 1)];
            if (number == 8) return Black;
            return number < 8 ? Red : Yellow;
        }

        /// <summary>The ruleset saved as <paramref name="id"/>; unknown ids (and saves from before rulesets) play Brazilian 8-ball.</summary>
        public static PoolRules FromId(int id)
        {
            for (var i = 0; i < All.Length; i++)
                if (All[i].Id == id) return All[i];
            return BrazilianEightBall;
        }
    }
}
