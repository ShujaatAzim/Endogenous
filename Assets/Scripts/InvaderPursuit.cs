using System.Collections.Generic;
using UnityEngine;

namespace Endogenous
{
    internal static class InvaderPursuit
    {
        private const float SightRange = 9.6f;
        private const float LostSightTime = 0.85f;
        private const float MaxPursuitTime = 5.0f;
        private const float ReturnWindow = 0.65f;
        private const float ReengageDelay = 2.65f;
        private const int MaxPursuers = 2;

        internal struct State
        {
            internal float StartedAt;
            internal float ProgressAt;
            internal float BestDistance;
            internal float LastSeenAt;
            internal Vector2 LastSeen;
            internal Battle.Cell Released;
            internal float ReturnUntil;
            internal float ReengageAfter;
        }

        internal static Battle.Cell ChooseTarget(Battle.Cell invader, Vector2 outpost, float now, List<Battle.Cell> cells)
        {
            ref State state = ref invader.Pursuit;
            Battle.Cell current = invader.Target;
            if (current?.Alive == true)
            {
                if (Continue(invader, current, outpost, now, ref state, cells))
                    return current;

                state.Released = current;
                state.ReengageAfter = now + ReengageDelay;
                state.ReturnUntil = now + ReturnWindow;
            }
            else if (current == null && now < invader.ReviewTargetAfter)
            {
                return null;
            }

            invader.Target = null;
            invader.ReviewTargetAfter = now + invader.TargetReviewInterval * 0.55f;
            bool regrouped = (invader.Position - outpost).sqrMagnitude <= 2.85f * 2.85f;
            float best = float.PositiveInfinity;
            foreach (Battle.Cell enemy in cells)
            {
                if (!enemy.Defender || !enemy.Alive || !Visible(invader, enemy))
                    continue;

                float distance = (enemy.Position - invader.Position).sqrMagnitude;
                float taskDistance = (enemy.Position - outpost).sqrMagnitude;
                bool contesting = taskDistance <= ControlPointBattle.Radius * ControlPointBattle.Radius;
                float reach = invader.MeleeRangeAgainst(enemy);
                bool inReach = distance <= reach * reach;
                if ((!inReach && (distance > 4.8f * 4.8f || taskDistance > 7.6f * 7.6f)) ||
                    (!contesting && !inReach && now < state.ReturnUntil) ||
                    (!contesting && !inReach && enemy == state.Released && (!regrouped || now < state.ReengageAfter)))
                    continue;
                if (!contesting && !inReach && PursuersOn(enemy, cells) >= MaxPursuers)
                    continue;

                float score = distance - (contesting ? 2.4f : 0f);
                if (score < best)
                {
                    best = score;
                    invader.Target = enemy;
                }
            }

            if (invader.Target != null)
            {
                state.StartedAt = state.ProgressAt = state.LastSeenAt = now;
                state.LastSeen = invader.Target.Position;
                state.BestDistance = Vector2.Distance(invader.Position, state.LastSeen);
            }
            return invader.Target;
        }

        internal static bool Visible(Battle.Cell invader, Battle.Cell target) =>
            (target.Position - invader.Position).sqrMagnitude <= SightRange * SightRange &&
            ArenaLine.ClearAcross(invader.Position, target.Position, points: true);

        private static bool Continue(Battle.Cell invader, Battle.Cell enemy, Vector2 outpost, float now, ref State state,
            List<Battle.Cell> cells)
        {
            bool visible = Visible(invader, enemy);
            if (visible)
            {
                state.LastSeen = enemy.Position;
                state.LastSeenAt = now;
                float distance = Vector2.Distance(invader.Position, enemy.Position);
                if (distance <= invader.MeleeRangeAgainst(enemy))
                {
                    state.ProgressAt = now;
                    state.BestDistance = distance;
                    return true;
                }
                if (distance < state.BestDistance - 0.24f)
                {
                    state.ProgressAt = now;
                    state.BestDistance = distance;
                }
                if ((enemy.Position - outpost).sqrMagnitude <= ControlPointBattle.Radius * ControlPointBattle.Radius)
                    return true;
            }

            if (now - state.LastSeenAt > LostSightTime)
                return false;

            float commitment = 1.2f + invader.RosterIndex % 4 * 0.13f;
            if (now - state.StartedAt < commitment)
                return true;

            float patience = 1.6f + invader.RosterIndex % 4 * 0.17f;
            return now - state.ProgressAt <= patience && now - state.StartedAt <= MaxPursuitTime &&
                (invader.Position - outpost).sqrMagnitude <= 9.4f * 9.4f &&
                (state.LastSeen - outpost).sqrMagnitude <= 11.3f * 11.3f &&
                ((state.LastSeen - outpost).sqrMagnitude < 3.6f * 3.6f || CloserPursuers(invader, enemy, state.LastSeen, cells) < MaxPursuers);
        }

        private static int CloserPursuers(Battle.Cell invader, Battle.Cell enemy, Vector2 position, List<Battle.Cell> cells)
        {
            float distance = (position - invader.Position).sqrMagnitude;
            int count = 0;
            foreach (Battle.Cell cell in cells)
            {
                if (cell == invader || cell.Defender || !cell.Alive || cell.Target != enemy)
                    continue;
                float otherDistance = (position - cell.Position).sqrMagnitude;
                if (otherDistance < distance || (otherDistance == distance && cell.RosterIndex < invader.RosterIndex))
                    count++;
            }
            return count;
        }

        private static int PursuersOn(Battle.Cell enemy, List<Battle.Cell> cells)
        {
            int count = 0;
            foreach (Battle.Cell cell in cells)
                if (!cell.Defender && cell.Alive && cell.Target == enemy)
                    count++;
            return count;
        }
    }
}
