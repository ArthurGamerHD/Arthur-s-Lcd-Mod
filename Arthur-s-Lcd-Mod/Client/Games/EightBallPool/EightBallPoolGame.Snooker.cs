using System;
using VRageMath;
using static LcdMod.Common.Helpers.Constants;

namespace LcdMod.Client.Games.EightBallPool
{
    // Six-red snooker on the pool engine's ball slots: 1-6 are the reds, 7-12 the colours from yellow to black (worth
    // 2 to 7), 13-15 stay off the table. Left out of the full rules: nominating a colour (the first colour hit is the
    // nomination), the free ball, the miss rule and the offender being put back in.
    public sealed partial class EightBallPoolGame
    {
        const int SNOOKER_FIRST_COLOUR = 7;
        const int SNOOKER_BLACK = 12;
        const int SNOOKER_MIN_FOUL = 4;

        static readonly string[] SnookerColourKeys =
        {
            "EightBallPool_SnookerYellow", "EightBallPool_SnookerGreen", "EightBallPool_SnookerBrown",
            "EightBallPool_SnookerBlue", "EightBallPool_SnookerPink", "EightBallPool_SnookerBlack"
        };

        readonly int[] _snookerScores = new int[3];
        // A red went down on the visit's last shot, so the next ball on is any colour.
        bool _snookerOnColour;

        static bool IsSnookerRed(int ball)
        {
            return ball >= 1 && ball < SNOOKER_FIRST_COLOUR;
        }

        static bool IsSnookerColour(int ball)
        {
            return ball >= SNOOKER_FIRST_COLOUR && ball <= SNOOKER_BLACK;
        }

        static int SnookerValue(int ball)
        {
            if (IsSnookerRed(ball)) return 1;
            return IsSnookerColour(ball) ? ball - SNOOKER_FIRST_COLOUR + 2 : 0;
        }

        // The baulk line runs through the D's centre; yellow sits on the D's right as seen from the baulk end (+Y),
        // green on its left, brown in the middle. Blue on the centre spot, pink halfway to the top cushion, black near it.
        static Vector2 SnookerSpot(int colour)
        {
            if (IsSnookerRed(colour)) return SinucaRedSpot;
            switch (colour)
            {
                case SNOOKER_FIRST_COLOUR: return new Vector2(CUE_SPAWN_X, CUE_SPAWN_Y + CUE_RESPAWN_RADIUS);
                case SNOOKER_FIRST_COLOUR + 1: return new Vector2(CUE_SPAWN_X, CUE_SPAWN_Y - CUE_RESPAWN_RADIUS);
                case SNOOKER_FIRST_COLOUR + 2: return new Vector2(CUE_SPAWN_X, CUE_SPAWN_Y);
                case SNOOKER_FIRST_COLOUR + 3: return new Vector2(0.5f, CUE_SPAWN_Y);
                case SNOOKER_FIRST_COLOUR + 4: return new Vector2(0.75f, CUE_SPAWN_Y);
                default: return new Vector2(0.909f, CUE_SPAWN_Y);
            }
        }

        void ResetSnookerState()
        {
            for (var i = 0; i < _snookerScores.Length; i++) _snookerScores[i] = 0;
            _snookerOnColour = false;
            _sinucaPhase = SinucaPhase.Opening;
            _sinucaCalled = -1;
        }

        void LoadSnookerState(EightBallPoolGameConfig config)
        {
            ResetSnookerState();
            if (config.SnookerScores != null)
                for (var i = 0; i < _snookerScores.Length && i < config.SnookerScores.Length; i++)
                    _snookerScores[i] = Math.Max(0, config.SnookerScores[i]);
            _snookerOnColour = config.SnookerOnColour;
            _sinucaPhase = config.SinucaPhase >= (int)SinucaPhase.Choice && config.SinucaPhase <= (int)SinucaPhase.MustFree
                ? (SinucaPhase)config.SinucaPhase : SinucaPhase.Choice;
            _sinucaCalled = config.SinucaCalled > 0 && config.SinucaCalled <= SNOOKER_BLACK ? config.SinucaCalled : -1;
        }

        // The reds form a triangle just behind the pink; the cue ball starts in hand, to be placed in the D.
        void RackSnooker()
        {
            for (var i = 1; i < BALL_COUNT; i++)
            {
                _balls[i].Velocity = Vector2.Zero;
                _balls[i].Pocketed = !_rules.HasBall(i);
                ClearPocketShrinkAnimation(i);
                ResetBallSpin(i);
            }

            if (_rules.SnookerReds == 1) _balls[1].Position = SinucaRedSpot;
            var gap = BALL_RADIUS * 2.08f;
            var apex = SnookerSpot(SNOOKER_FIRST_COLOUR + 4).X + gap;
            var red = 1;
            for (var row = 0; row < 3 && _rules.SnookerReds > 1; row++)
            {
                for (var col = 0; col <= row; col++)
                    _balls[red++].Position = new Vector2(apex + row * gap * 0.88f, CUE_SPAWN_Y + (col - row * 0.5f) * gap);
            }
            for (var colour = SNOOKER_FIRST_COLOUR; colour <= SNOOKER_BLACK; colour++)
                _balls[colour].Position = SnookerSpot(colour);

            _balls[CUE_BALL].Pocketed = true;
            _balls[CUE_BALL].Velocity = Vector2.Zero;
            ClearPocketShrinkAnimation(CUE_BALL);
        }

        bool SnookerRedsLeftAtShotStart()
        {
            for (var i = 1; i < SNOOKER_FIRST_COLOUR; i++)
                if (!_shotStartPocketed[i]) return true;
            return false;
        }

        bool SnookerRedsLeft()
        {
            for (var i = 1; i < SNOOKER_FIRST_COLOUR; i++)
                if (!_balls[i].Pocketed) return true;
            return false;
        }

        int LowestSnookerColourLeft(bool atShotStart)
        {
            for (var i = SNOOKER_FIRST_COLOUR; i <= SNOOKER_BLACK; i++)
                if (!(atShotStart ? _shotStartPocketed[i] : _balls[i].Pocketed)) return i;
            return -1;
        }

        void ResolveSnookerShot(int shooter, int opponent)
        {
            if (_rules.IsSinuca)
            {
                ResolveSinucaShot(shooter, opponent);
                return;
            }
            var redsAtStart = SnookerRedsLeftAtShotStart();
            var onAnyColour = _snookerOnColour;
            // The ball on: a red while any remain (a colour after each potted one), then the colours in order.
            var onBall = onAnyColour || redsAtStart ? -1 : LowestSnookerColourLeft(true);
            var onRed = !onAnyColour && redsAtStart;
            var first = _firstHitBall;

            var foul = false;
            string reason = null;
            var penalty = SNOOKER_MIN_FOUL;
            if (_shotCueBallPocketed || _balls[CUE_BALL].Pocketed)
            {
                foul = true;
                reason = Loc(MOD_PREFIX + "EightBallPool_Scratch");
            }

            if (first <= 0)
            {
                foul = true;
                if (reason == null) reason = Loc(MOD_PREFIX + "EightBallPool_NoObjectBallHit");
                if (onBall > 0) penalty = Math.Max(penalty, SnookerValue(onBall));
            }
            else
            {
                var firstLegal = onRed ? IsSnookerRed(first) : onAnyColour ? IsSnookerColour(first) : first == onBall;
                penalty = Math.Max(penalty, SnookerValue(first));
                if (onBall > 0) penalty = Math.Max(penalty, SnookerValue(onBall));
                if (!firstLegal)
                {
                    foul = true;
                    if (reason == null) reason = FormatLoc(MOD_PREFIX + "EightBallPool_SnookerHitFirst", SnookerBallName(first));
                }
            }

            var points = 0;
            var potted = 0;
            foreach (var ball in _shotPocketedBalls)
            {
                if (ball == CUE_BALL) continue;
                potted++;
                var legal = onRed ? IsSnookerRed(ball) : onAnyColour ? ball == first && IsSnookerColour(ball) : ball == onBall;
                if (legal)
                {
                    points += SnookerValue(ball);
                    continue;
                }
                foul = true;
                penalty = Math.Max(penalty, SnookerValue(ball));
                if (reason == null) reason = FormatLoc(MOD_PREFIX + "EightBallPool_SnookerPotted", SnookerBallName(ball));
            }

            // The colour after the last red counts like any colour after a red: it comes back.
            var blackEndsFrame = !redsAtStart && !onAnyColour;
            var frameOver = false;
            foreach (var ball in _shotPocketedBalls)
            {
                if (!IsSnookerColour(ball)) continue;
                if (blackEndsFrame && ball == SNOOKER_BLACK && ball == onBall)
                {
                    frameOver = true;
                    if (!foul) RegisterCapturedBall(ball, shooter);
                    continue;
                }
                if (!foul && blackEndsFrame && ball == onBall) RegisterCapturedBall(ball, shooter);
                else RespotSnookerBall(ball);
            }
            if (!foul && onRed)
                foreach (var ball in _shotPocketedBalls)
                    if (IsSnookerRed(ball)) RegisterCapturedBall(ball, shooter);
            ReconcileCapturedBalls();
            _shotPocketedBalls.Clear();
            _needsSaveWhenIdle = true;

            if (foul)
            {
                _snookerScores[opponent] += penalty;
                _snookerOnColour = false;
                _currentPlayer = opponent;
                _lastStatusMessage = FormatLoc(MOD_PREFIX + "EightBallPool_SnookerFoul",
                    reason ?? Loc(MOD_PREFIX + "EightBallPool_IllegalShot"), penalty, opponent);
            }
            else if (potted > 0)
            {
                _snookerScores[shooter] += points;
                _snookerOnColour = onRed;
                _currentPlayer = shooter;
                _lastStatusMessage = FormatLoc(MOD_PREFIX + "EightBallPool_SnookerScored", shooter, points);
            }
            else
            {
                _snookerOnColour = false;
                _currentPlayer = opponent;
                _lastStatusMessage = BuildSnookerTurnStatus();
            }

            if (frameOver) EndSnookerFrame(shooter);
        }

        // Level scores after the black: it goes back on its spot and the other player shoots at it from the D.
        void EndSnookerFrame(int lastShooter)
        {
            var one = _snookerScores[PLAYER_ONE];
            var two = _snookerScores[PLAYER_TWO];
            if (one == two)
            {
                RespotSnookerBall(SNOOKER_BLACK);
                _capturedBy[SNOOKER_BLACK] = 0;
                ReconcileCapturedBalls();
                _currentPlayer = OtherPlayer(lastShooter);
                _balls[CUE_BALL].Pocketed = true;
                ClearPocketShrinkAnimation(CUE_BALL);
                _cueBallInHand = true;
                _lastStatusMessage = FormatLoc(MOD_PREFIX + "EightBallPool_SnookerRespotBlack", _currentPlayer);
                return;
            }
            var winner = one > two ? PLAYER_ONE : PLAYER_TWO;
            SetGameOver(winner, FormatLoc(MOD_PREFIX + "EightBallPool_WinSnooker", winner, Math.Max(one, two), Math.Min(one, two)));
        }

        // Back on its own spot, or the highest free one, or as near its own spot as it fits.
        void RespotSnookerBall(int colour)
        {
            var target = SnookerSpot(colour);
            if (!IsSnookerSpotFree(colour, target))
            {
                var found = false;
                for (var other = SNOOKER_BLACK; other >= SNOOKER_FIRST_COLOUR && !found; other--)
                {
                    var spot = SnookerSpot(other);
                    if (!IsSnookerSpotFree(colour, spot)) continue;
                    target = spot;
                    found = true;
                }
                if (!found) target = NearestFreeSnookerSpot(colour, target);
            }
            _balls[colour].Position = target;
            _balls[colour].Velocity = Vector2.Zero;
            _balls[colour].Pocketed = false;
            ClearPocketShrinkAnimation(colour);
            ResetBallSpin(colour);
        }

        bool IsSnookerSpotFree(int ball, Vector2 position)
        {
            var radius = GetBallPhysicsRadius(ball);
            for (var i = 0; i < BALL_COUNT; i++)
            {
                if (i == ball || _balls[i].Pocketed) continue;
                var minDistance = radius + GetBallPhysicsRadius(i);
                if (Vector2.DistanceSquared(position, _balls[i].Position) < minDistance * minDistance * 1.08f) return false;
            }
            return true;
        }

        Vector2 NearestFreeSnookerSpot(int ball, Vector2 desired)
        {
            var radius = GetBallPhysicsRadius(ball);
            var step = radius * 0.5f;
            for (var ring = 1; ring < 60; ring++)
            {
                var samples = ring * 8;
                for (var i = 0; i < samples; i++)
                {
                    var a = Math.PI * 2.0 * i / samples;
                    var candidate = ClampToTable(desired + new Vector2((float)Math.Cos(a), (float)Math.Sin(a)) * step * ring, radius);
                    if (IsSnookerSpotFree(ball, candidate)) return candidate;
                }
            }
            return desired;
        }

        string SnookerBallName(int ball)
        {
            if (IsSnookerRed(ball)) return Loc(MOD_PREFIX + (_rules.IsSinuca ? "EightBallPool_SinucaRed" : "EightBallPool_SnookerRed"));
            return IsSnookerColour(ball) ? Loc(MOD_PREFIX + SnookerColourKeys[ball - SNOOKER_FIRST_COLOUR]) : FormatLoc(MOD_PREFIX + "EightBallPool_BallNameGeneric", ball);
        }

        string BuildSnookerTurnStatus()
        {
            if (_rules.IsSinuca) return BuildSinucaTurnStatus();
            if (_snookerOnColour) return FormatLoc(MOD_PREFIX + "EightBallPool_SnookerOnColour", _currentPlayer);
            if (SnookerRedsLeft()) return FormatLoc(MOD_PREFIX + "EightBallPool_SnookerOnRed", _currentPlayer);
            var colour = LowestSnookerColourLeft(false);
            if (colour < 0) return FormatLoc(MOD_PREFIX + "EightBallPool_PlayerToShoot", _currentPlayer);
            return FormatLoc(MOD_PREFIX + "EightBallPool_SnookerOnBall", _currentPlayer, SnookerBallName(colour));
        }
    }
}
