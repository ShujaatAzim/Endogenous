using System.Collections.Generic;
using UnityEngine;
using Gate = Endogenous.ArenaLine.Gate;
using Kind = Endogenous.Battle.CellKind;

namespace Endogenous
{
    internal sealed class ControlPointBattle
    {
        internal enum Side { Neutral, Allies, Invaders }

        internal const int PointCount = 2;
        internal const int BaseSpawn = PointCount;
        internal const float BaseRadius = 3.25f;
        internal const float Radius = 1.95f;
        internal const float CaptureTime = 2.2f;
        internal const float VictoryHold = 10f;
        private const float RedeployDelay = 3f;
        private const float AssignmentReview = 0.85f;
        private const float AssignmentHold = 2.2f;
        private const float PackApproachRange = 3.2f;

        internal sealed class Point
        {
            internal readonly Vector2 Position;
            internal readonly string Name;
            internal Side Owner;
            internal Side Capturing;
            internal float Progress;
            internal bool AlliesPresent;
            internal bool InvadersPresent;
            internal bool Contested => AlliesPresent && InvadersPresent;

            internal Point(Gate gate, string name)
            {
                Position = new Vector2(ArenaLine.GateX(gate, points: true), ArenaLine.Crossing);
                Name = name;
            }

            internal bool CanSpawn(Side side) => Owner == side &&
                (side == Side.Allies ? !InvadersPresent : !AlliesPresent);
        }

        internal readonly Point[] Points = { new(Gate.Left, "Open Tissue"), new(Gate.Right, "Narrow Channel") };
        internal Side ScoringSide { get; private set; }
        internal float AlliedHoldTime { get; private set; }
        internal float InvaderHoldTime { get; private set; }
        internal Side Winner { get; private set; }

        private readonly List<Battle.Cell> cells;
        private float elapsed;
        private float nextReview;

        internal ControlPointBattle(List<Battle.Cell> cells) => this.cells = cells;

        internal void BeginStep(float delta, Battle.Cell controlled)
        {
            elapsed += delta;
            if (elapsed < nextReview)
                return;

            nextReview = elapsed + AssignmentReview;
            AssignTeam(true, controlled);
            AssignTeam(false, controlled);
        }

        internal void FinishStep(float delta, int playerSlot)
        {
            foreach (Point point in Points)
                UpdatePoint(point, delta);

            ScoreHold(delta);
            if (Winner != Side.Neutral)
                return;

            for (int i = 0; i < cells.Count; i++)
            {
                Battle.Cell cell = cells[i];
                if (cell.Alive)
                    continue;
                if (cell.RespawnAt <= 0f)
                    cell.RespawnAt = elapsed + (i == playerSlot ? RedeployDelay : 5f + i % 3 * 0.32f);
                if (i == playerSlot || cell.RespawnAt > elapsed)
                    continue;

                Side side = cell.Defender ? Side.Allies : Side.Invaders;
                int preferred = cell.PointAssignment;
                int spawn = Points[preferred].CanSpawn(side) ? preferred : Points[1 - preferred].CanSpawn(side) ? 1 - preferred : BaseSpawn;
                Spawn(i, spawn);
            }
        }

        private void ScoreHold(float delta)
        {
            Side owner = Points[0].Owner;
            ScoringSide = Side.Neutral;
            if (owner == Side.Neutral || !Points[0].CanSpawn(owner) || !Points[1].CanSpawn(owner))
                return;

            ScoringSide = owner;
            float total = (owner == Side.Allies ? AlliedHoldTime : InvaderHoldTime) + delta;
            if (total >= VictoryHold - 0.001f)
            {
                total = VictoryHold;
                Winner = owner;
            }
            if (owner == Side.Allies)
                AlliedHoldTime = total;
            else
                InvaderHoldTime = total;
        }

        internal float PlayerWait(int slot) => slot < 0 ? 0f : Mathf.Max(0f, cells[slot].RespawnAt - elapsed);

        internal bool PlayerCanSpawn(int slot, int spawn) => slot >= 0 && Winner == Side.Neutral && PlayerWait(slot) <= 0f &&
            (spawn == BaseSpawn || (spawn >= 0 && spawn < PointCount && Points[spawn].CanSpawn(Side.Allies)));

        internal Battle.Cell Spawn(int slot, int spawn)
        {
            Battle.Cell old = cells[slot];
            bool homeBase = spawn == BaseSpawn;
            int lane = homeBase ? old.PointAssignment : spawn;
            bool ally = old.Defender;
            Vector2 origin = homeBase ? BaseFor(ally) : Points[lane].Position + Vector2.up * (ally ? -3.25f : 3.25f);
            Vector2 safest = origin;
            float best = float.NegativeInfinity;
            for (int i = 0; i < 9; i++)
            {
                Vector2 location = origin + new Vector2((i % 3 - 1) * 1.18f, (i / 3 - 1) * 1.1f);
                float gap = float.PositiveInfinity;
                foreach (Battle.Cell other in cells)
                {
                    if (other.Alive)
                    {
                        float distance = Vector2.Distance(location, other.Position) - other.BodyRadius;
                        if (other.Defender != ally)
                            distance -= 2.4f;
                        gap = Mathf.Min(gap, distance);
                    }
                }
                float score = Mathf.Min(gap, 4f) - (location - origin).sqrMagnitude * 0.1f;
                if (score > best)
                {
                    safest = location;
                    best = score;
                }
            }

            var replacement = new Battle.Cell(ally ? Kind.Neutrophil : Kind.Invader, safest, slot, control: true) { PointAssignment = lane };
            cells[slot] = replacement;
            return replacement;
        }

        internal static Vector2 BaseFor(bool allied) =>
            new(0f, ArenaLine.Crossing + (allied ? -11.7f : 11.7f));

        internal static Vector2 StartingPosition(int slot, bool allied)
        {
            float flank = slot % 2 == 0 ? -1f : 1f;
            int rank = slot / 2;
            var offset = new Vector2(flank * (1.0f + rank % 2 * 1.35f), (rank / 2 - 0.5f) * 1.5f);
            return BaseFor(allied) + Vector2.ClampMagnitude(offset, BaseRadius - 0.025f);
        }

        internal Battle.Cell TargetFor(Battle.Cell cell)
        {
            if (!cell.Defender)
                return InvaderPursuit.ChooseTarget(cell, Points[cell.PointAssignment].Position, elapsed, cells);

            var current = cell.Target;
            bool valid = current != null && CanEngage(cell, current, 5.4f);
            if (elapsed < cell.ReviewTargetAfter && (current == null || valid))
                return current;

            cell.ReviewTargetAfter = elapsed + cell.TargetReviewInterval;
            Battle.Cell choice = valid ? current : null;
            float best = valid ? (current.Position - cell.Position).sqrMagnitude * 0.76f : float.PositiveInfinity;
            foreach (Battle.Cell enemy in cells)
            {
                if (enemy == current || !CanEngage(cell, enemy, 4.8f))
                    continue;
                float score = (enemy.Position - cell.Position).sqrMagnitude;
                if (score < best)
                {
                    choice = enemy;
                    best = score;
                }
            }
            cell.Target = choice;
            return choice;
        }

        internal Vector2 CombatPosition(Battle.Cell cell, Battle.Cell target)
        {
            if (cell.Defender)
                return target.Position;
            if (!InvaderPursuit.Visible(cell, target))
                return cell.Pursuit.LastSeen;

            Vector2 approach = cell.Position - target.Position;
            if (approach.sqrMagnitude > PackApproachRange * PackApproachRange)
                return target.Position;

            // When a pack reaches melee distance, followers fan out around the lead pursuer.
            Battle.Cell lead = cell;
            foreach (Battle.Cell peer in cells)
            {
                if (peer.Defender || !peer.Alive || peer.Target != target ||
                    (peer.Position - target.Position).sqrMagnitude > PackApproachRange * PackApproachRange)
                    continue;
                if (peer.Pursuit.StartedAt < lead.Pursuit.StartedAt ||
                    (peer.Pursuit.StartedAt == lead.Pursuit.StartedAt && peer.RosterIndex < lead.RosterIndex))
                    lead = peer;
            }
            if (lead == cell)
                return target.Position;

            Vector2 outward = approach.normalized;
            Vector2 tangent = new(-outward.y, outward.x);
            float flank = cell.RosterIndex / 2 % 2 == 0 ? 1f : -1f;
            Vector2 position = target.Position + outward * 0.55f + tangent * (flank * 0.95f);
            float edge = Battle.ArenaHalfSize - cell.BodyRadius;
            bool reachable = Mathf.Abs(position.x) <= edge && Mathf.Abs(position.y) <= edge &&
                ArenaLine.ClearAcross(cell.Position, position, cell.BodyRadius, points: true) &&
                ArenaLine.ClearAcross(position, target.Position, points: true) &&
                (ArenaLine.Move(target.Position, position, cell.BodyRadius, points: true) - position).sqrMagnitude < 0.001f;
            return reachable ? position : target.Position;
        }

        internal Vector2 DestinationFor(Battle.Cell cell)
        {
            Point point = Points[cell.PointAssignment];
            float side = cell.Defender ? -1f : 1f;
            // Let the front rank enter the ring and keep adjacent slots spread around it.
            int lane = cell.RosterIndex / 2 % 4;
            return point.Position + new Vector2((lane % 2 == 0 ? -1f : 1f) * (lane < 2 ? 0.62f : 1.30f),
                side * (lane < 2 ? 0.38f : 0.93f));
        }

        private bool CanEngage(Battle.Cell cell, Battle.Cell enemy, float sight)
        {
            if (!enemy.Alive || cell.Defender == enemy.Defender ||
                !ArenaLine.ClearAcross(cell.Position, enemy.Position, points: true))
                return false;
            float range = (cell.Position - enemy.Position).sqrMagnitude;
            return range <= sight * sight && (range <= 1.8f * 1.8f ||
                (enemy.Position - Points[cell.PointAssignment].Position).sqrMagnitude <= 7.5f * 7.5f);
        }

        private void UpdatePoint(Point point, float delta)
        {
            point.AlliesPresent = point.InvadersPresent = false;
            foreach (Battle.Cell cell in cells)
            {
                if (!cell.Alive || (cell.Position - point.Position).sqrMagnitude > Radius * Radius)
                    continue;
                if (cell.Defender)
                    point.AlliesPresent = true;
                else
                    point.InvadersPresent = true;
            }

            Side occupying = point.Contested ? Side.Neutral : point.AlliesPresent ? Side.Allies :
                point.InvadersPresent ? Side.Invaders : Side.Neutral;
            if (occupying == Side.Neutral || occupying == point.Owner)
            {
                point.Capturing = Side.Neutral;
                point.Progress = 0f;
                return;
            }

            point.Progress = point.Capturing == occupying ? point.Progress + delta : delta;
            point.Capturing = occupying;
            if (point.Progress >= CaptureTime - 0.001f)
            {
                point.Owner = occupying;
                point.Capturing = Side.Neutral;
                point.Progress = 0f;
            }
        }

        private void AssignTeam(bool allies, Battle.Cell controlled)
        {
            int left = 0, right = 0, leftThreats = 0, rightThreats = 0;
            foreach (Battle.Cell cell in cells)
            {
                if (!cell.Alive)
                    continue;
                if (cell.Defender == allies && cell != controlled)
                {
                    if (cell.PointAssignment == 0)
                        left++;
                    else
                        right++;
                }
                else if (cell.Defender != allies)
                {
                    if ((cell.Position - Points[0].Position).sqrMagnitude <= 6f * 6f)
                        leftThreats++;
                    if ((cell.Position - Points[1].Position).sqrMagnitude <= 6f * 6f)
                        rightThreats++;
                }
            }

            int reserve = Mathf.Min(2, (left + right) / 2);
            Side side = allies ? Side.Allies : Side.Invaders;
            float leftPressure = Pressure(Points[0], side, leftThreats) / (left + 1);
            float rightPressure = Pressure(Points[1], side, rightThreats) / (right + 1);
            if (left > reserve && rightPressure > leftPressure + 0.24f)
                Reassign(allies, controlled, 0, 1);
            else if (right > reserve && leftPressure > rightPressure + 0.24f)
                Reassign(allies, controlled, 1, 0);
        }

        private static float Pressure(Point point, Side side, int threats) =>
            0.7f + threats * 0.57f + (point.Owner == side ? 0f : 1.2f) + (point.Contested ? 0.5f : 0f);

        private void Reassign(bool allies, Battle.Cell controlled, int from, int to)
        {
            Battle.Cell choice = null;
            float best = float.PositiveInfinity;
            foreach (Battle.Cell cell in cells)
            {
                if (!cell.Alive || cell.Defender != allies || cell == controlled || cell.PointAssignment != from ||
                    cell.PointReassignAfter > elapsed || (cell.Target?.Alive == true &&
                        (!allies || (cell.Position - cell.Target.Position).sqrMagnitude < 2f * 2f)))
                    continue;
                float score = (cell.Position - Points[to].Position).sqrMagnitude;
                if (score < best)
                {
                    choice = cell;
                    best = score;
                }
            }
            if (choice == null)
                return;

            choice.PointAssignment = to;
            choice.PointReassignAfter = elapsed + AssignmentHold;
            choice.Target = null;
            choice.ReviewTargetAfter = 0f;
        }
    }
}
