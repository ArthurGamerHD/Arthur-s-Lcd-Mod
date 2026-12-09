using System;
using System.Collections.Generic;
using VRage.Game.GUI.TextPanel;
using VRageMath;

namespace LcdMod.Client.Games.EightBallPool
{
    // The optional bounce guide: where the cue ball first makes contact, and what follows from that one contact.
    public sealed partial class EightBallPoolGame
    {
        const float GUIDE_MAX_DISTANCE = 1.2f;
        const float GUIDE_AFTER_LENGTH = 0.3f;

        enum GuideHit
        {
            None,
            Ball,
            Rail,
            Pocket
        }

        bool _bounceGuide;

        void DrawBounceGuide(List<MySprite> sprites, Vector2 direction, Color lineColor, Color ghostColor)
        {
            var cue = _balls[CUE_BALL].Position;
            var cueRadius = GetBallPhysicsRadius(CUE_BALL);
            var thickness = Math.Max(1.5f, _ballScreenRadius * 0.08f);
            float distance;
            int ball;
            Vector2 railNormal;
            var hit = CastBall(cue, direction, cueRadius, CUE_BALL, -1, GUIDE_MAX_DISTANCE, out distance, out ball, out railNormal);
            var contact = cue + direction * distance;

            DrawLine(sprites, ToScreen(cue + direction * cueRadius * 1.4f), ToScreen(contact), thickness, lineColor);
            sprites.Add(new MySprite { Type = SpriteType.TEXTURE, Data = "Circle", Position = ToScreen(contact),
                Size = new Vector2(GetBallScreenRadius(CUE_BALL) * 2f), Color = ghostColor, Alignment = TextAlignment.CENTER });

            var afterColor = new Color(lineColor.R, lineColor.G, lineColor.B, 120);
            if (hit == GuideHit.Ball)
            {
                // Collisions hand the object ball the cue ball's velocity along the line of centres; the cue ball
                // keeps the rest, at right angles to it. Each path is drawn as long as its share of the speed.
                var target = _balls[ball].Position;
                var normal = Vector2.Normalize(target - contact);
                var objectShare = Math.Max(0f, Vector2.Dot(direction, normal));
                var objectRadius = GetBallPhysicsRadius(ball);
                DrawGuidePath(sprites, target, normal, objectRadius, GUIDE_AFTER_LENGTH * objectShare, ball, CUE_BALL,
                    thickness, new Color(255, 255, 255, 150), objectRadius);

                var cueAfter = direction - normal * objectShare;
                var cueShare = cueAfter.Length();
                if (cueShare > 0.01f)
                    DrawGuidePath(sprites, contact, cueAfter / cueShare, cueRadius, GUIDE_AFTER_LENGTH * cueShare, CUE_BALL, ball,
                        thickness, afterColor, 0f);
            }
            else if (hit == GuideHit.Rail)
            {
                var reflected = direction - railNormal * (2f * Vector2.Dot(direction, railNormal));
                DrawGuidePath(sprites, contact, reflected, cueRadius, GUIDE_AFTER_LENGTH, CUE_BALL, -1, thickness, afterColor, 0f);
            }
        }

        // Drawn up to whatever it would hit next; that second contact is not followed.
        void DrawGuidePath(List<MySprite> sprites, Vector2 start, Vector2 direction, float radius, float length,
            int ignoreA, int ignoreB, float thickness, Color color, float startOffset)
        {
            if (length <= startOffset) return;
            float distance;
            int ball;
            Vector2 railNormal;
            CastBall(start, direction, radius, ignoreA, ignoreB, length, out distance, out ball, out railNormal);
            if (distance <= startOffset) return;
            DrawLine(sprites, ToScreen(start + direction * startOffset), ToScreen(start + direction * distance), thickness, color);
        }

        // How far a ball of the given radius rolls from start along direction (unit length) before it touches another
        // ball or a straight rail, or reaches a pocket opening, up to maxDistance.
        GuideHit CastBall(Vector2 start, Vector2 direction, float radius, int ignoreA, int ignoreB, float maxDistance,
            out float distance, out int ball, out Vector2 railNormal)
        {
            distance = maxDistance;
            ball = -1;
            railNormal = Vector2.Zero;
            var hit = GuideHit.None;

            for (var i = 0; i < BALL_COUNT; i++)
            {
                if (i == ignoreA || i == ignoreB || _balls[i].Pocketed) continue;
                var reach = radius + GetBallPhysicsRadius(i);
                var fromBall = start - _balls[i].Position;
                var along = Vector2.Dot(fromBall, direction);
                var outside = fromBall.LengthSquared() - reach * reach;
                if (outside < 0f || along > 0f) continue;
                var discriminant = along * along - outside;
                if (discriminant < 0f) continue;
                var t = -along - (float)Math.Sqrt(discriminant);
                if (t < 0f || t >= distance) continue;
                distance = t;
                ball = i;
                hit = GuideHit.Ball;
            }

            CastRail(start, direction, radius, true, radius, new Vector2(0f, 1f), 0, 1, 2, ref distance, ref hit, ref ball, ref railNormal);
            CastRail(start, direction, radius, true, TABLE_HEIGHT - radius, new Vector2(0f, -1f), 3, 4, 5, ref distance, ref hit, ref ball, ref railNormal);
            CastRail(start, direction, radius, false, radius, new Vector2(1f, 0f), 0, -1, 3, ref distance, ref hit, ref ball, ref railNormal);
            CastRail(start, direction, radius, false, 1f - radius, new Vector2(-1f, 0f), 2, -1, 5, ref distance, ref hit, ref ball, ref railNormal);
            return hit;
        }

        // One side of the table: the plane the ball's centre reaches when it touches that cushion, and the pockets
        // along it (middle = -1 for a short side). A touch between pocket mouths is a cushion; elsewhere an opening.
        void CastRail(Vector2 start, Vector2 direction, float radius, bool horizontal, float plane, Vector2 inward,
            int firstPocket, int middlePocket, int lastPocket, ref float distance, ref GuideHit hit, ref int ball, ref Vector2 railNormal)
        {
            var speedToward = horizontal ? direction.Y : direction.X;
            if (speedToward * (horizontal ? inward.Y : inward.X) >= 0f) return;
            var t = ((horizontal ? plane - start.Y : plane - start.X)) / speedToward;
            if (t < 0f || t >= distance) return;

            var across = horizontal ? start.X + direction.X * t : start.Y + direction.Y * t;
            var onCushion = middlePocket < 0
                ? IsBetweenMouths(across, firstPocket, lastPocket, horizontal)
                : IsBetweenMouths(across, firstPocket, middlePocket, horizontal) || IsBetweenMouths(across, middlePocket, lastPocket, horizontal);
            distance = t;
            ball = -1;
            hit = onCushion ? GuideHit.Rail : GuideHit.Pocket;
            railNormal = inward;
        }

        bool IsBetweenMouths(float across, int fromPocket, int toPocket, bool horizontal)
        {
            Vector2 a;
            Vector2 b;
            GetPocketMouthEndpoints(fromPocket, out a, out b);
            var start = horizontal ? Math.Max(a.X, b.X) : Math.Max(a.Y, b.Y);
            GetPocketMouthEndpoints(toPocket, out a, out b);
            var end = horizontal ? Math.Min(a.X, b.X) : Math.Min(a.Y, b.Y);
            return across >= start && across <= end;
        }
    }
}
