using System.Collections.Generic;
using UnityEngine;
using Gate = Endogenous.ArenaLine.Gate;

namespace Endogenous
{
    internal sealed class DefenseAssignments
    {
        private const float RefreshInterval = 0.25f;
        private const float AssignmentHold = 1f;
        private const float TrackingMargin = 0.55f;
        private const float SwitchDistanceRatioSquared = 0.8f * 0.8f;
        private const float InterceptSight = 4.75f;
        private const float SightingRange = 11f;
        private const float SightingMemory = 2.1f;
        private const float ProgressInterval = 0.34f;
        private const float DetourDuration = 0.52f;

        private struct FrontStatus
        {
            internal Battle.Cell Lead;
            internal float DistanceSquared;
            internal int Invaders;
            internal float Strength;

            internal void Observe(Battle.Cell cell, float distanceSquared)
            {
                Invaders++;
                Strength += cell.Health / cell.MaxHealth;
                if (Lead == null || distanceSquared < DistanceSquared)
                {
                    Lead = cell;
                    DistanceSquared = distanceSquared;
                }
            }

            internal float Pressure => Invaders / (Battle.SiteRadius + Mathf.Sqrt(DistanceSquared));
        }

        private readonly List<Battle.Cell> cells;
        private readonly Battle.Mission mission;
        private Battle.Cell previousControlled;
        internal readonly TeamObjective Objective;
        private float elapsed;
        private float nextRefresh;
        private float leftRetreatUntil;
        private float rightRetreatUntil;
        private float leftPushUntil;
        private float rightPushUntil;

        internal DefenseAssignments(List<Battle.Cell> cells, Battle.Mission mission)
        {
            this.cells = cells;
            this.mission = mission;
            Objective = new TeamObjective(cells, mission);
        }

        internal void Update(float delta, Battle.Cell controlled, float captureProgress)
        {
            elapsed += delta;
            Objective.Update(delta, captureProgress, controlled);
            if (elapsed < nextRefresh && controlled == previousControlled)
                return;

            nextRefresh = elapsed + RefreshInterval;
            previousControlled = controlled;
            Refresh(controlled);
        }

        internal void UpdateMovementClock(float delta) => elapsed += delta;

        internal Battle.Cell TargetFor(Battle.Cell defender)
        {
            if (Objective.Current != TeamObjective.Priority.Routine)
                return Objective.TargetFor(defender);

            Battle.Cell current = defender.Target;
            bool valid = current != null && CanTarget(defender, current, true);
            if ((current == null || valid) && elapsed < defender.ReviewTargetAfter)
                return current;

            defender.ReviewTargetAfter = elapsed + defender.TargetReviewInterval;
            Battle.Cell closest = valid ? current : null;
            float best = valid ? (defender.Position - current.Position).sqrMagnitude * SwitchDistanceRatioSquared
                : float.PositiveInfinity;
            foreach (Battle.Cell invader in cells)
            {
                if (invader == current || !CanTarget(defender, invader, false))
                    continue;

                float distance = (defender.Position - invader.Position).sqrMagnitude;
                if (distance < best)
                {
                    closest = invader;
                    best = distance;
                }
            }

            defender.Target = closest;
            return closest;
        }

        private bool CanTarget(Battle.Cell defender, Battle.Cell invader, bool tracking)
        {
            if (invader.Defender || !invader.Alive ||
                !ArenaLine.ClearAcross(defender.Position, invader.Position))
                return false;
            float margin = tracking ? TrackingMargin : 0f;
            if (FallingBack(defender) && (defender.Position.y > ArenaLine.Crossing - 1.1f ||
                invader.Position.y > ArenaLine.Crossing - 0.45f))
                return false;

            float distance = (invader.Position - defender.Position).sqrMagnitude;
            float sight = InterceptSight + margin;
            return distance <= sight * sight &&
                (invader.ObservedGate == defender.Assignment || distance <= 2.1f * 2.1f ||
                 (mission == Battle.Mission.Hold && Battle.InsideTissue(invader)));
        }

        private void Refresh(Battle.Cell controlled)
        {
            FrontStatus left = default;
            FrontStatus right = default;
            foreach (Battle.Cell cell in cells)
            {
                if (cell.Defender || !cell.Alive)
                    continue;

                if (Spotted(cell))
                {
                    cell.LastSeen = cell.Position;
                    cell.ObservedGate = ArenaLine.NearGate(cell.Position);
                    cell.SeenUntil = elapsed + SightingMemory;
                }
                if (cell.SeenUntil > elapsed)
                {
                    Vector2 objective = mission == Battle.Mission.Take ? Battle.RidgeSite : Battle.Site;
                    float distance = (cell.LastSeen - objective).sqrMagnitude;
                    if (cell.ObservedGate == Gate.Left)
                        left.Observe(cell, distance);
                    else
                        right.Observe(cell, distance);
                }

            }

            int available = 0;
            int leftCount = 0;
            int rightCount = 0;
            float leftStrength = 0f;
            float rightStrength = 0f;
            foreach (Battle.Cell cell in cells)
            {
                if (!cell.Alive || !cell.Defender || cell == controlled)
                    continue;

                available++;
                if (cell.Assignment == Gate.Left)
                {
                    leftCount++;
                    leftStrength += cell.Health / cell.MaxHealth;
                }
                else if (cell.Assignment == Gate.Right)
                {
                    rightCount++;
                    rightStrength += cell.Health / cell.MaxHealth;
                }
            }

            if (mission == Battle.Mission.Hold)
            {
                UpdateRetreat(left, leftCount, leftStrength, ref leftRetreatUntil);
                UpdateRetreat(right, rightCount, rightStrength, ref rightRetreatUntil);
                UpdatePush(left, right, leftCount, leftStrength, leftRetreatUntil, ref leftPushUntil);
                UpdatePush(right, left, rightCount, rightStrength, rightRetreatUntil, ref rightPushUntil);
            }
            // Leave lookouts at both openings while strength permits, even with no sightings.
            int reserve = Mathf.Min(2, available / 2);
            int leftGoal = reserve;
            int rightGoal = reserve;
            for (int i = leftGoal + rightGoal; i < available; i++)
            {
                float leftPriority = (0.08f + left.Pressure) / (leftGoal + 1) * (leftRetreatUntil > elapsed ? 1.25f : 1f);
                float rightPriority = (0.08f + right.Pressure) / (rightGoal + 1) * (rightRetreatUntil > elapsed ? 1.25f : 1f);
                if (leftPriority >= rightPriority)
                    leftGoal++;
                else
                    rightGoal++;
            }

            FillFront(Gate.Left, FrontFocus(Gate.Left, left), controlled, leftGoal, rightGoal, ref leftCount, ref rightCount);
            FillFront(Gate.Right, FrontFocus(Gate.Right, right), controlled, rightGoal, leftGoal, ref rightCount, ref leftCount);
            PlaceInterceptors(controlled);
        }

        private bool Spotted(Battle.Cell invader)
        {
            foreach (Battle.Cell cell in cells)
            {
                if (cell.Defender && cell.Alive &&
                    (cell.Position - invader.Position).sqrMagnitude <= SightingRange * SightingRange &&
                    ArenaLine.ClearAcross(cell.Position, invader.Position))
                    return true;
            }
            return false;
        }

        private void UpdateRetreat(FrontStatus front, int defenders, float strength, ref float until)
        {
            if (front.Invaders == 0)
            {
                until = 0f;
                return;
            }

            bool thinLine = defenders == 1 && front.Invaders >= 4;
            bool losingFight = front.Invaders > strength * 2.5f && strength < defenders * 0.78f;
            if (defenders > 0 && front.DistanceSquared < 9f * 9f && (thinLine || losingFight))
                until = elapsed + 1.6f;
        }

        private static Vector2 FrontFocus(Gate gate, FrontStatus front) => front.Lead != null
            ? front.Lead.LastSeen : new Vector2(ArenaLine.GateX(gate), ArenaLine.Crossing);

        private void UpdatePush(FrontStatus lane, FrontStatus other, int allies, float strength, float retreat, ref float until)
        {
            if (allies < 2 || retreat > elapsed || strength < allies * 0.58f ||
                lane.Strength > strength * 1.15f)
            {
                until = 0f;
                return;
            }

            bool canExploit = lane.Invaders > 0 && lane.DistanceSquared < 11.5f * 11.5f &&
                strength >= lane.Strength + 0.75f;
            bool flankIsOpen = lane.Invaders == 0 && other.Invaders > 0;
            if (canExploit || flankIsOpen)
                until = elapsed + 1.65f;
        }

        internal bool Advancing(Battle.Cell cell) => cell.Assignment != Gate.None &&
            (mission == Battle.Mission.Take || (cell.Assignment == Gate.Left ? leftPushUntil : rightPushUntil) > elapsed);

        private bool FallingBack(Battle.Cell cell) => cell.Assignment switch
        {
            Gate.Left => leftRetreatUntil > elapsed,
            Gate.Right => rightRetreatUntil > elapsed,
            _ => false
        };

        private void FillFront(Gate front, Vector2 focus, Battle.Cell controlled, int goal, int otherGoal,
            ref int count, ref int otherCount)
        {
            while (count < goal)
            {
                Battle.Cell closest = null;
                float bestDistance = float.PositiveInfinity;
                bool needsHeavy = goal >= 2 && !cells.Exists(cell => cell.Alive && cell != controlled &&
                    cell.Kind == Battle.CellKind.Macrophage && cell.Assignment == front);
                foreach (Battle.Cell cell in cells)
                {
                    if (!cell.Alive || !cell.Defender || cell == controlled || cell.Assignment == front)
                        continue;

                    bool alreadyAssigned = cell.Assignment != Gate.None;
                    if (alreadyAssigned && (otherCount <= otherGoal || elapsed < cell.ReassignAfter))
                        continue;
                    if (alreadyAssigned && closest != null && closest.Assignment == Gate.None)
                        continue;

                    float distance = (cell.Position - focus).sqrMagnitude;
                    if (needsHeavy && cell.Kind == Battle.CellKind.Macrophage)
                        distance -= 70f;
                    if (distance < bestDistance ||
                        (!alreadyAssigned && closest != null && closest.Assignment != Gate.None))
                    {
                        closest = cell;
                        bestDistance = distance;
                    }
                }

                if (closest == null)
                    return;
                if (closest.Assignment != Gate.None)
                    otherCount--;
                AssignFront(closest, front);
                closest.ReassignAfter = elapsed + AssignmentHold;
                count++;
            }
        }

        private static void AssignFront(Battle.Cell cell, Gate front)
        {
            cell.Assignment = front;
            cell.Target = null;
            cell.ReviewTargetAfter = 0f;
        }

        private void PlaceInterceptors(Battle.Cell controlled)
        {
            int left = 0;
            int right = 0;
            foreach (Battle.Cell cell in cells)
            {
                if (!cell.Alive || cell == controlled || cell.Assignment == Gate.None)
                    continue;

                int slot = cell.Assignment == Gate.Left ? left++ : right++;
                int column = slot % 3;
                int lateral = column == 2 ? -1 : column;
                float gateX = ArenaLine.GateX(cell.Assignment);
                bool heavy = cell.Kind == Battle.CellKind.Macrophage;
                if (mission == Battle.Mission.Take)
                {
                    float side = cell.Assignment == Gate.Left ? -1f : 1f;
                    cell.InterceptPosition = Battle.RidgeSite + new Vector2(side * (1.1f + lateral * 0.85f),
                        (heavy ? 0.65f : 1.45f) - slot / 3 * 0.83f);
                }
                else
                {
                    float depth = FallingBack(cell) ? 2.8f : heavy ? 0.95f : 1.25f;
                    if (Advancing(cell))
                        depth = heavy ? -1.65f : -2.9f;
                    cell.InterceptPosition = new Vector2(gateX + lateral * 1.28f,
                        ArenaLine.Crossing - depth - slot / 3 * 1.12f);
                }
            }
        }

        internal string Activity(Battle.Cell cell)
        {
            if (Objective.Current == TeamObjective.Priority.PreventLoss)
                return cell.DetourUntil > elapsed ? "Returning · blocked" : "Returning to tissue";
            if (Objective.Current == TeamObjective.Priority.SecureWin)
                return cell.DetourUntil > elapsed ? "Securing ridge · blocked" : "Securing ridge";
            if (FallingBack(cell))
                return "Falling back";
            if (cell.DetourUntil > elapsed)
                return "Blocked · moving around";
            return Advancing(cell) ? cell.Kind == Battle.CellKind.Macrophage ? "Heavy advance" : "Pushing up" : null;
        }

        internal void EndApproach(Battle.Cell cell)
        {
            cell.CheckProgressAt = 0f;
            cell.DetourUntil = 0f;
            cell.MovementTarget = null;
        }

        internal Vector2 Steer(Battle.Cell cell, Battle.Cell target, Vector2 destination)
        {
            if ((destination - cell.Position).sqrMagnitude < 0.12f * 0.12f)
            {
                EndApproach(cell);
                return destination;
            }

            if (cell.MovementTarget != target || cell.CheckProgressAt <= 0f ||
                (target == null && (destination - cell.ProgressGoal).sqrMagnitude > 1.5f * 1.5f))
            {
                cell.MovementTarget = target;
                cell.DetourUntil = 0f;
                RememberProgress(cell, destination);
            }

            if (cell.DetourUntil > elapsed && (cell.Position - cell.DetourWaypoint).sqrMagnitude > 0.15f * 0.15f)
                return cell.DetourWaypoint;

            if (cell.DetourUntil > 0f)
            {
                cell.DetourUntil = 0f;
                RememberProgress(cell, destination);
            }
            if (elapsed < cell.CheckProgressAt)
                return destination;

            float progress = Vector2.Distance(cell.ProgressOrigin, cell.ProgressGoal) -
                Vector2.Distance(cell.Position, cell.ProgressGoal);
            RememberProgress(cell, destination);
            Vector2 forward = (destination - cell.Position).normalized;
            if (progress >= 0.24f || !TeammateAhead(cell, forward))
                return destination;

            var side = new Vector2(-forward.y, forward.x);
            Vector2 left = cell.Position + forward * 0.55f + side * 1.35f;
            Vector2 right = cell.Position + forward * 0.55f - side * 1.35f;
            cell.DetourWaypoint = Clearance(cell, left) >= Clearance(cell, right) ? left : right;
            cell.DetourUntil = elapsed + DetourDuration;
            return cell.DetourWaypoint;
        }

        private void RememberProgress(Battle.Cell cell, Vector2 destination)
        {
            cell.ProgressOrigin = cell.Position;
            cell.ProgressGoal = destination;
            cell.CheckProgressAt = elapsed + ProgressInterval;
        }

        private bool TeammateAhead(Battle.Cell cell, Vector2 direction)
        {
            foreach (Battle.Cell other in cells)
            {
                if (other == cell || !other.Alive || other.Defender != cell.Defender)
                    continue;

                Vector2 offset = other.Position - cell.Position;
                float along = Vector2.Dot(offset, direction);
                float clearance = cell.BodyRadius + other.BodyRadius + 0.1f;
                if (along > 0f && along < 1.7f && (offset - direction * along).sqrMagnitude < clearance * clearance)
                    return true;
            }
            return false;
        }

        private float Clearance(Battle.Cell cell, Vector2 point)
        {
            if (Mathf.Abs(point.x) > Battle.ArenaHalfSize || Mathf.Abs(point.y) > Battle.ArenaHalfSize ||
                !ArenaLine.ClearAcross(cell.Position, point, cell.BodyRadius, mission == Battle.Mission.Control))
                return float.NegativeInfinity;

            float gap = float.PositiveInfinity;
            foreach (Battle.Cell other in cells)
            {
                if (other != cell && other.Alive)
                    gap = Mathf.Min(gap, Vector2.Distance(point, other.Position) - other.BodyRadius);
            }
            return gap;
        }
    }
}
