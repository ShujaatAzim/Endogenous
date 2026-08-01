using System.Collections.Generic;
using UnityEngine;

namespace Endogenous
{
    internal sealed class TeamObjective
    {
        internal enum Priority { Routine, PreventLoss, SecureWin }

        private const float SettleTime = 0.55f;
        private const float TargetReview = 0.26f;
        private const float ReturnRadius = Battle.SiteRadius + 1.5f;

        private readonly List<Battle.Cell> cells;
        private readonly Battle.Mission mission;
        private readonly Vector2 position;
        private Battle.Cell controlled;
        private float elapsed;
        private float settleUntil;

        internal Priority Current { get; private set; }

        internal TeamObjective(List<Battle.Cell> cells, Battle.Mission mission)
        {
            this.cells = cells;
            this.mission = mission;
            position = mission == Battle.Mission.Hold ? Battle.Site : Battle.RidgeSite;
        }

        internal void Update(float delta, float captureProgress, Battle.Cell controlled)
        {
            elapsed += delta;
            this.controlled = controlled;
            Priority urgent = Priority.Routine;
            if (mission == Battle.Mission.Hold)
            {
                int nearby = 0;
                foreach (Battle.Cell cell in cells)
                {
                    if (cell.Defender || !cell.Alive)
                        continue;

                    float distance = (cell.Position - position).sqrMagnitude;
                    if (distance <= Battle.SiteRadius * Battle.SiteRadius ||
                        (distance <= ReturnRadius * ReturnRadius && ++nearby >= 2))
                    {
                        urgent = Priority.PreventLoss;
                        break;
                    }
                }
            }
            else if (captureProgress >= 0.55f)
            {
                urgent = Priority.SecureWin;
            }

            if (urgent != Priority.Routine)
                settleUntil = elapsed + SettleTime;
            else if (elapsed < settleUntil)
                return;

            if (urgent == Current)
                return;

            Current = urgent;
            foreach (Battle.Cell cell in cells)
            {
                if (!cell.Defender)
                    continue;
                cell.ObjectiveTarget = null;
                cell.ReviewObjectiveAfter = 0f;
            }
        }

        internal Battle.Cell TargetFor(Battle.Cell cell)
        {
            Battle.Cell existing = cell.ObjectiveTarget;
            bool relevant = Relevant(existing);
            if (relevant && (elapsed < cell.ReviewObjectiveAfter ||
                ((existing.Position - cell.Position).sqrMagnitude <= cell.AiRange * cell.AiRange &&
                 ArenaLine.ClearAcross(cell.Position, existing.Position))))
                return existing;
            if (existing == null && elapsed < cell.ReviewObjectiveAfter)
                return null;

            cell.ReviewObjectiveAfter = elapsed + TargetReview;
            Battle.Cell choice = null;
            float best = float.PositiveInfinity;
            foreach (Battle.Cell enemy in cells)
            {
                if (!Relevant(enemy))
                    continue;

                float distance = ArenaLine.RouteDistance(cell.Position, enemy.Position, cell.BodyRadius);
                float firstHit = Mathf.Max(cell.Cooldown, Mathf.Max(0f, distance - cell.MeleeRangeAgainst(enemy)) / cell.AiSpeed);
                // An estimate can change the order of targets, even when every arrival looks late.
                float score = firstHit + CountEngaged(enemy, cell) * 0.45f - (float)enemy.TimeInTissue * 0.65f;
                if (enemy == existing)
                    score -= 0.18f;
                if (score < best)
                {
                    best = score;
                    choice = enemy;
                }
            }
            cell.ObjectiveTarget = choice;
            return choice;
        }

        internal Vector2 DestinationFor(Battle.Cell cell)
        {
            // Allied cells already in the ring keep their ground while their teammates approach.
            return (position - cell.Position).sqrMagnitude <= 1.95f * 1.95f ? cell.Position : position;
        }

        private bool Relevant(Battle.Cell enemy)
        {
            if (enemy == null || enemy.Defender || !enemy.Alive)
                return false;

            float radius = Current == Priority.PreventLoss ? ReturnRadius : Battle.SiteRadius + 1.05f;
            return (enemy.Position - position).sqrMagnitude <= radius * radius;
        }

        private int CountEngaged(Battle.Cell enemy, Battle.Cell self)
        {
            int count = 0;
            foreach (Battle.Cell cell in cells)
                if (cell.Defender && cell.Alive && cell != controlled && cell != self && cell.ObjectiveTarget == enemy)
                    count++;
            return count;
        }
    }
}
