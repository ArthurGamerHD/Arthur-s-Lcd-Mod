using System;
using System.Collections.Generic;
using LcdMod.Client.Helpers;
using VRage.Game.GUI.TextPanel;
using VRageMath;
using static LcdMod.Common.Helpers.Constants;

namespace LcdMod.Client.Games.EightBallPool
{
    // Brazilian sinuca on the snooker layout, with the one red in slot 1. Left out: calling the pocket, and the
    // opening shot's ban on leaving the opponent snookered.
    public sealed partial class EightBallPoolGame
    {
        const int SINUCA_MISSED_PENALTY_SHOT = 7;

        // Stored in the save as an int; Choice stays 0 so a save without the field reads as an ordinary turn.
        enum SinucaPhase
        {
            Choice,
            Opening,
            SecondFree,
            MustFree
        }

        // Halfway between the pink and the right side cushion, as seen from the baulk end.
        static readonly Vector2 SinucaRedSpot = new Vector2(0.75f, CUE_SPAWN_Y + (TABLE_HEIGHT - CUE_SPAWN_Y) * 0.5f);
        static readonly Color SinucaRingColor = new Color(255, 214, 0);

        SinucaPhase _sinucaPhase = SinucaPhase.Opening;
        int _sinucaCalled = -1;

        bool CanCallSinucaBalls => _sinucaPhase == SinucaPhase.Choice || _sinucaPhase == SinucaPhase.SecondFree;

        int LowestSinucaBall(bool atShotStart)
        {
            for (var i = 1; i <= SNOOKER_BLACK; i++)
                if (_rules.HasBall(i) && !(atShotStart ? _shotStartPocketed[i] : _balls[i].Pocketed)) return i;
            return -1;
        }

        // The ball the next shot is played at: the opening and a free shot after a penalty one have theirs forced;
        // otherwise the called ball, or the free shot (the lowest ball) until the shooter calls another.
        int SinucaCalledBall()
        {
            if (_shotInProgress) return _sinucaCalled;
            if (CanCallSinucaBalls && _sinucaCalled > 0 && _rules.HasBall(_sinucaCalled) && !_balls[_sinucaCalled].Pocketed)
                return _sinucaCalled;
            return LowestSinucaBall(false);
        }

        bool BeginSinucaShot()
        {
            var called = SinucaCalledBall();
            if (called <= 0) return false;
            _sinucaCalled = called;
            return true;
        }

        int SinucaBallAt(Vector2 tablePoint)
        {
            for (var i = 1; i <= SNOOKER_BLACK; i++)
            {
                if (!_rules.HasBall(i) || _balls[i].Pocketed) continue;
                var reach = GetBallPhysicsRadius(i) * 1.15f;
                if (Vector2.DistanceSquared(tablePoint, _balls[i].Position) <= reach * reach) return i;
            }
            return -1;
        }

        bool IsSinucaCallTarget(Vector2 tablePoint)
        {
            if (!CanCallSinucaBalls) return false;
            var ball = SinucaBallAt(tablePoint);
            return ball > 0 && ball != SinucaCalledBall();
        }

        // A click on a ball other than the called one calls it instead of shooting; any other click shoots.
        bool TryCallSinucaBall(Vector2 tablePoint)
        {
            var ball = SinucaBallAt(tablePoint);
            if (ball <= 0 || ball == SinucaCalledBall()) return false;
            if (!CanCallSinucaBalls)
            {
                _script.PlaySounds(AudioHelper.HudUnable);
                return true;
            }
            _sinucaCalled = ball;
            Save();
            return true;
        }

        void ResolveSinucaShot(int shooter, int opponent)
        {
            var called = _sinucaCalled;
            var phase = _sinucaPhase;
            var penaltyShot = phase == SinucaPhase.Choice && called != LowestSinucaBall(true);
            var freeShot = phase == SinucaPhase.MustFree || phase == SinucaPhase.Choice && !penaltyShot;
            var first = _firstHitBall;
            _sinucaCalled = -1;

            string reason = null;
            if (_shotCueBallPocketed || _balls[CUE_BALL].Pocketed) reason = Loc(MOD_PREFIX + "EightBallPool_Scratch");
            if (first <= 0)
            {
                if (reason == null) reason = Loc(MOD_PREFIX + "EightBallPool_NoObjectBallHit");
            }
            else if (first != called && reason == null)
                reason = FormatLoc(MOD_PREFIX + "EightBallPool_SnookerHitFirst", SnookerBallName(first));

            var penalty = Math.Max(SNOOKER_MIN_FOUL, Math.Max(SnookerValue(called), SnookerValue(first)));
            var calledPotted = false;
            foreach (var ball in _shotPocketedBalls)
            {
                if (ball == CUE_BALL) continue;
                if (ball == called)
                {
                    calledPotted = true;
                    continue;
                }
                penalty = Math.Max(penalty, SnookerValue(ball));
                if (reason == null) reason = FormatLoc(MOD_PREFIX + "EightBallPool_SnookerPotted", SnookerBallName(ball));
            }
            if (phase == SinucaPhase.Opening && calledPotted && reason == null) reason = Loc(MOD_PREFIX + "EightBallPool_SinucaOpeningPotted");
            if (penaltyShot && !calledPotted && reason == null) reason = Loc(MOD_PREFIX + "EightBallPool_SinucaPenaltyMissed");
            if (penaltyShot) penalty = SINUCA_MISSED_PENALTY_SHOT;
            var foul = reason != null;

            var staysDown = !foul && calledPotted && freeShot;
            foreach (var ball in _shotPocketedBalls)
            {
                if (ball == CUE_BALL) continue;
                if (staysDown && ball == called) RegisterCapturedBall(ball, shooter);
                else RespotSnookerBall(ball);
            }
            ReconcileCapturedBalls();
            _shotPocketedBalls.Clear();
            _needsSaveWhenIdle = true;

            if (foul)
            {
                _snookerScores[opponent] += penalty;
                _sinucaPhase = SinucaPhase.Choice;
                _currentPlayer = opponent;
                _lastStatusMessage = FormatLoc(MOD_PREFIX + "EightBallPool_SnookerFoul", reason, penalty, opponent);
                return;
            }

            if (phase == SinucaPhase.Opening || !calledPotted)
            {
                _sinucaPhase = SinucaPhase.Choice;
                _currentPlayer = opponent;
                _lastStatusMessage = phase == SinucaPhase.Opening ? string.Empty
                    : FormatLoc(MOD_PREFIX + "EightBallPool_SinucaMissed", shooter, SnookerBallName(called));
                return;
            }

            var points = SnookerValue(called);
            _snookerScores[shooter] += points;
            _currentPlayer = shooter;
            _lastStatusMessage = FormatLoc(MOD_PREFIX + "EightBallPool_SnookerScored", shooter, points);
            _sinucaPhase = staysDown ? SinucaPhase.SecondFree : penaltyShot ? SinucaPhase.MustFree : SinucaPhase.Choice;
            if (staysDown && LowestSinucaBall(false) < 0)
            {
                _sinucaPhase = SinucaPhase.Choice;
                EndSnookerFrame(shooter);
            }
        }

        string BuildSinucaTurnStatus()
        {
            if (_sinucaPhase == SinucaPhase.Opening) return FormatLoc(MOD_PREFIX + "EightBallPool_SinucaOpening", _currentPlayer);
            var lowest = LowestSinucaBall(false);
            if (lowest < 0) return FormatLoc(MOD_PREFIX + "EightBallPool_PlayerToShoot", _currentPlayer);
            var called = SinucaCalledBall();
            if (_sinucaPhase == SinucaPhase.SecondFree)
                return called == lowest ? FormatLoc(MOD_PREFIX + "EightBallPool_SinucaSecondFree", _currentPlayer)
                    : FormatLoc(MOD_PREFIX + "EightBallPool_SinucaFreeShot", _currentPlayer, SnookerBallName(called));
            if (_sinucaPhase == SinucaPhase.MustFree)
                return FormatLoc(MOD_PREFIX + "EightBallPool_SinucaFreeShot", _currentPlayer, SnookerBallName(called));
            if (called == lowest) return FormatLoc(MOD_PREFIX + "EightBallPool_SinucaChoose", _currentPlayer, SnookerBallName(lowest));
            return FormatLoc(MOD_PREFIX + "EightBallPool_SinucaPenaltyShot", _currentPlayer, SnookerBallName(called));
        }

        // The last shot's outcome stays up, followed by what the shooter has to do now.
        string BuildSinucaStatusText()
        {
            var turn = BuildSinucaTurnStatus();
            return string.IsNullOrEmpty(_lastStatusMessage) || _lastStatusMessage == turn ? turn : _lastStatusMessage + " " + turn;
        }

        void DrawSinucaCalledRing(List<MySprite> sprites)
        {
            if (!_rules.IsSinuca || _gameOver) return;
            var ball = SinucaCalledBall();
            if (ball <= 0 || _balls[ball].Pocketed) return;
            DrawArc(sprites, ToScreen(_balls[ball].Position), GetBallScreenRadius(ball) * 1.45f, 0f, MathHelper.TwoPi, 32,
                Math.Max(1.5f, _ballScreenRadius * 0.2f), SinucaRingColor);
        }
    }
}
