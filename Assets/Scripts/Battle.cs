using System.Collections.Generic;
using UnityEngine;

namespace Endogenous
{
    internal sealed class Battle
    {
        internal const float ArenaHalfSize = 21f;
        internal const float SiteRadius = 3f;
        internal const float InfectionTime = 3f;
        internal const float SwingRange = 1.8f;
        internal const float SprintDuration = 1f;
        internal const float SprintCooldown = 10f;
        internal const float MacrophageScale = 1.25f;
        internal const float SprintMultiplier = 1.55f;
        private const float PeerInvaderHealth = 60f;
        private const float PeerInvaderDamage = 17f;
        private const float PeerInvaderCooldown = 0.95f;
        private const float ControlInvaderHealth = 48f;
        private const float ControlInvaderDamage = 13f;
        private const float ControlInvaderScale = 0.76f;
        private const float SwarmPursuitSpeed = 3.25f;
        private const float ContactTolerance = 0.001f;
        private static readonly Vector3 InvaderBodySize = new(0.76f, 0.7f, 1.03f);
        private static readonly Vector3 NeutrophilBodySize = InvaderBodySize * 1.10f;
        internal static readonly Vector2 Site = new(0f, -4f);
        internal static readonly Vector2 RidgeSite = new(0f, 7.2f);

        internal enum CellKind { Neutrophil, Macrophage, Invader }
        internal enum EntryPattern { Split, LeftHeavy, RightFlank }
        internal enum Mission { Hold, Take, Control }

        internal sealed class Cell
        {
            internal readonly CellKind Kind;
            internal readonly float MaxHealth;
            internal readonly Vector3 BodySize;
            internal readonly float BodyRadius;
            internal readonly float TargetReviewInterval;
            internal readonly float AiDamage;
            internal readonly float AttackCooldown;
            internal readonly int RosterIndex;
            internal readonly bool SwarmInvader;
            internal Vector2 GuardPost;
            internal Vector2 Position;
            internal Vector2 Facing;
            internal float Health;
            internal float Cooldown;
            internal float Flash;
            internal float SprintRemaining;
            internal float SprintRecharge;
            internal double TimeInTissue;
            internal ArenaLine.Gate Assignment;
            internal ArenaLine.Gate ObservedGate;
            internal Vector2 LastSeen;
            internal float SeenUntil;
            internal ArenaLine.Gate RouteGate;
            internal Cell AssaultTarget;
            internal float ReviewAssaultAfter;
            internal float ReassignAfter;
            internal Cell Target;
            internal Cell ObjectiveTarget;
            internal float ReviewObjectiveAfter;
            internal float ReviewTargetAfter;
            internal Vector2 InterceptPosition;
            internal Cell MovementTarget;
            internal Vector2 ProgressOrigin;
            internal Vector2 ProgressGoal;
            internal float CheckProgressAt;
            internal Vector2 DetourWaypoint;
            internal float DetourUntil;
            internal int PointAssignment;
            internal float PointReassignAfter;
            internal float RespawnAt;
            internal InvaderPursuit.State Pursuit;
            internal bool Defender => Kind != CellKind.Invader;
            internal bool Alive => Health > 0f;
            internal bool Cleaves => Kind == CellKind.Macrophage;
            internal float SwingHalfAngle => Cleaves ? 55f : 25f;
            internal float AiSpeed => Kind switch
            {
                CellKind.Neutrophil => 3.65f,
                CellKind.Macrophage => 2.8f,
                _ => SwarmInvader ? 2.8f : 2.45f
            };
            internal float AiRange => Defender ? 1.55f : 1.25f;

            internal Cell(CellKind kind, Vector2 position, int slot, bool siege = false, bool control = false)
            {
                Kind = kind;
                RosterIndex = slot;
                SwarmInvader = control && !Defender;
                Position = position;
                Facing = Defender ? Vector2.up : Vector2.down;
                GuardPost = position;
                BodySize = kind switch
                {
                    CellKind.Neutrophil => NeutrophilBodySize,
                    CellKind.Macrophage => NeutrophilBodySize * MacrophageScale,
                    _ => InvaderBodySize * (SwarmInvader ? ControlInvaderScale : 1f)
                };
                BodyRadius = Mathf.Max(BodySize.x, BodySize.z) * 0.5f;
                TargetReviewInterval = 0.50f + slot % 5 * 0.07f;
                AiDamage = kind switch
                {
                    CellKind.Neutrophil => 12f,
                    CellKind.Macrophage => 18f,
                    _ => siege ? 7f : control ? ControlInvaderDamage : PeerInvaderDamage
                };
                AttackCooldown = kind switch
                {
                    CellKind.Neutrophil => 0.65f,
                    CellKind.Macrophage => 0.85f,
                    _ => siege ? 1.15f : PeerInvaderCooldown
                };
                MaxHealth = kind switch
                {
                    CellKind.Neutrophil => 65f,
                    CellKind.Macrophage => 95f,
                    _ => siege ? 27f : control ? ControlInvaderHealth : PeerInvaderHealth
                };
                Health = MaxHealth;
            }

            internal float MeleeRangeAgainst(Cell target) =>
                Mathf.Max(AiRange, BodyRadius + target.BodyRadius + 0.07f);
        }

        internal enum Outcome { Fighting, Cleared, Infected, Taken, Repelled, PointsHeld, PointsLost }

        internal readonly struct Swing
        {
            internal readonly Vector2 Origin;
            internal readonly Vector2 Direction;
            internal readonly bool Connected;
            internal readonly float HalfAngle;
            internal readonly bool Cleaves;

            internal Swing(Cell source, bool connected)
            {
                Origin = source.Position;
                Direction = source.Facing;
                Connected = connected;
                HalfAngle = source.SwingHalfAngle;
                Cleaves = source.Cleaves;
            }
        }

        internal readonly List<Cell> Cells = new();
        internal readonly DefenseAssignments Defense;
        internal readonly ControlPointBattle Control;
        private readonly InvaderOrders assault;
        internal readonly int DefenderSlots;
        internal readonly EntryPattern Pattern;
        internal readonly Mission ObjectiveMode;
        internal Vector2 Objective => ObjectiveMode == Mission.Take ? RidgeSite : Site;
        internal Cell Controlled { get; private set; }
        internal Cell FallenCell { get; private set; }
        private int redeploySlot = -1;
        internal float RedeployWait => Control?.PlayerWait(redeploySlot) ?? 0f;
        internal bool AwaitingHandoff => FallenCell != null && Result == Outcome.Fighting;
        internal float CaptureProgress { get; private set; }
        internal bool Contested { get; private set; }
        internal int Defenders { get; private set; }
        internal int Enemies { get; private set; }
        internal bool Spectating { get; private set; }
        internal Outcome Result { get; private set; }

        internal Battle(int defenders, int enemies, EntryPattern pattern = EntryPattern.Split, Mission mission = Mission.Hold,
            bool siege = false)
        {
            DefenderSlots = defenders;
            Pattern = pattern;
            ObjectiveMode = mission;
            int macrophages = mission == Mission.Control ? 0 : Mathf.RoundToInt(defenders * 0.3f);
            int guardsPlaced = 0;
            for (int i = 0; i < defenders; i++)
            {
                int slot = i - 1;
                Vector2 offset = i == 0 ? new Vector2(0f, 3.2f) :
                    new Vector2((slot % 4 - 1.5f) * 1.65f, 1.2f - slot / 4 * 1.55f);
                bool macrophage = (i + 1) * macrophages / defenders > i * macrophages / defenders;
                if (macrophage)
                {
                    float angle = 0.55f + 2f * Mathf.PI * guardsPlaced / macrophages;
                    offset = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * 2.2f;
                    guardsPlaced++;
                }
                int lane = i % 2;
                Vector2 position = mission == Mission.Control
                    ? ControlPointBattle.StartingPosition(i, true) : Site + offset;
                Cells.Add(new Cell(macrophage ? CellKind.Macrophage : CellKind.Neutrophil, position, i) { PointAssignment = lane });
            }

            int leftEntrants = 0;
            int rightEntrants = 0;
            for (int i = 0; i < enemies; i++)
            {
                bool left = pattern switch
                {
                    EntryPattern.LeftHeavy => i % 5 != 4,
                    EntryPattern.RightFlank => i % 3 == 0,
                    _ => i % 2 == 0
                };
                int slot = left ? leftEntrants++ : rightEntrants++;
                float x = (left ? -10.5f : 10.5f) + (slot % 8 - 3.5f) * 1.45f;
                float start = pattern == EntryPattern.RightFlank && !left ? 8.6f : left ? 11.4f : 13.2f;
                float z = start + slot / 8 * 1.48f;
                if (mission == Mission.Take)
                {
                    x = (left ? -ArenaLine.GateOffset : ArenaLine.GateOffset) + (slot % 4 - 1.5f) * 1.35f;
                    z = ArenaLine.Crossing + 1.55f + slot / 4 * 1.4f;
                    if (slot % 4 == 3)
                        x = left ? -1.7f : 1.7f;
                    if (pattern == EntryPattern.RightFlank && !left)
                        z += 1.6f;
                }
                int lane = i % 2;
                Vector2 position = mission == Mission.Control ? ControlPointBattle.StartingPosition(i, false) : new Vector2(x, z);
                Cells.Add(new Cell(CellKind.Invader, position, mission == Mission.Control ? defenders + i : i,
                    siege, control: mission == Mission.Control) { PointAssignment = lane });
            }

            if (mission == Mission.Control)
                Control = new ControlPointBattle(Cells);
            ResolveContacts(48);
            for (int i = 0; i < DefenderSlots; i++)
                Cells[i].GuardPost = Cells[i].Position;

            Defenders = defenders;
            Enemies = enemies;
            Controlled = defenders > 0 ? Cells[0] : null;
            Defense = new DefenseAssignments(Cells, mission);
            assault = new InvaderOrders(Cells);
        }

        internal void ToggleSpectator()
        {
            if (AwaitingHandoff)
                return;

            Spectating = !Spectating;
            Controlled = Spectating || Result != Outcome.Fighting ? null : ClosestDefender(Site);
        }

        internal bool TakeControl(int defenderIndex)
        {
            if (Control != null || !AwaitingHandoff || defenderIndex < 0 || defenderIndex >= DefenderSlots)
                return false;

            Cell cell = Cells[defenderIndex];
            if (!cell.Alive)
                return false;

            Controlled = cell;
            FallenCell = null;
            return true;
        }

        internal bool CanRedeployAt(int spawn) => AwaitingHandoff &&
            Control?.PlayerCanSpawn(redeploySlot, spawn) == true;

        internal bool Redeploy(int spawn)
        {
            if (!CanRedeployAt(spawn))
                return false;

            Controlled = Control.Spawn(redeploySlot, spawn);
            redeploySlot = -1;
            FallenCell = null;
            return true;
        }

        internal Swing? Step(float delta, Vector2 movement, Vector2 aim, bool attacking, bool sprinting = false,
            bool aimVisible = true)
        {
            if (Result != Outcome.Fighting)
                return null;

            if (Control != null)
            {
                Control.BeginStep(delta, Controlled);
                Defense.UpdateMovementClock(delta);
            }
            else
            {
                Defense.Update(delta, Controlled, CaptureProgress);
                assault.Update(delta);
            }
            Swing? swing = null;
            foreach (Cell cell in Cells)
            {
                if (!cell.Alive)
                    continue;

                if (Control == null && CapturesObjective(cell))
                    cell.TimeInTissue = InsideObjective(cell) ? cell.TimeInTissue + delta : 0d;

                cell.Cooldown = Mathf.Max(0f, cell.Cooldown - delta);
                cell.Flash = Mathf.Max(0f, cell.Flash - delta);
                if (cell == Controlled)
                {
                    if (sprinting)
                        StartSprint(cell);
                    float speed = cell.Kind == CellKind.Neutrophil ? 6.2f : 4.5f;
                    Move(cell, Vector2.ClampMagnitude(movement, 1f) * MovementDistance(cell, speed, delta));
                    Face(cell, aimVisible ? aim - cell.Position : movement);
                    if (attacking && cell.Cooldown == 0f)
                    {
                        cell.Cooldown = cell.Cleaves ? 0.68f : 0.48f;
                        swing = new Swing(cell, StrikeArc(cell, SwingRange, cell.Cleaves ? 20f : 13f));
                    }
                }
                else
                {
                    Act(cell, delta);
                }

                cell.SprintRemaining = Mathf.Max(0f, cell.SprintRemaining - delta);
                cell.SprintRecharge = Mathf.Max(0f, cell.SprintRecharge - delta);
            }

            ResolveContacts(10);
            if (Controlled != null && !Controlled.Alive)
            {
                FallenCell = Controlled;
                redeploySlot = Control == null ? -1 : Cells.IndexOf(Controlled);
                Controlled = null;
            }
            if (Control != null)
            {
                Control.FinishStep(delta, redeploySlot);
                ResolvePointBattle();
            }
            else
            {
                ResolveObjective();
            }
            return swing;
        }

        private void Act(Cell cell, float delta)
        {
            if (Control != null)
            {
                ActAtPoint(cell, delta);
                return;
            }

            float speed = cell.AiSpeed;
            Cell blocker = cell.Defender ? null : ObjectiveMode == Mission.Take
                ? assault.Defend(cell) : assault.Engage(cell);
            Cell target = cell.Defender ? Defense.TargetFor(cell) : blocker ?? ClosestDefender(cell.Position, cell);
            float range = target != null ? cell.MeleeRangeAgainst(target) : 0f;
            bool targetInReach = target != null && (target.Position - cell.Position).sqrMagnitude <= range * range &&
                ClearAcross(cell.Position, target.Position);

            if (target != null)
                Face(cell, target.Position - cell.Position);
            if (targetInReach && cell.Cooldown == 0f)
            {
                if (cell.Cleaves)
                    StrikeArc(cell, cell.AiRange, cell.AiDamage);
                else
                    Hit(target, cell.AiDamage);
                cell.Cooldown = cell.AttackCooldown;
            }

            if (cell.Defender)
            {
                if (targetInReach)
                {
                    Defense.EndApproach(cell);
                    return;
                }

                TeamObjective.Priority priority = Defense.Objective.Current;
                Vector2 destination = target?.Position ?? (priority == TeamObjective.Priority.Routine
                    ? cell.InterceptPosition : Defense.Objective.DestinationFor(cell));
                if ((priority == TeamObjective.Priority.PreventLoss || (target != null && InsideTissue(target))) &&
                    (destination - cell.Position).sqrMagnitude > 1.7f * 1.7f)
                    StartSprint(cell);
                ArenaLine.Gate gate = priority != TeamObjective.Priority.Routine
                    ? ArenaLine.FastestGate(cell.Position, destination) : cell.Assignment;
                Vector2 route = ArenaLine.Route(cell.Position, destination, cell.BodyRadius, gate);
                Vector2 next = Defense.Steer(cell, target, route);
                if (target == null)
                    Face(cell, next - cell.Position);
                MoveToward(cell, next, MovementDistance(cell, speed, delta));
            }
            else if (blocker != null && blocker.Alive)
            {
                if (targetInReach)
                    Defense.EndApproach(cell);
                else
                    AdvanceInvader(cell, blocker.Position, blocker, delta);
            }
            else if (ObjectiveMode == Mission.Take)
            {
                AdvanceInvader(cell, cell.GuardPost, target, delta);
            }
            else if (!InsideTissue(cell))
            {
                AdvanceInvader(cell, Site, target, delta);
            }
        }

        private void ActAtPoint(Cell cell, float delta)
        {
            Cell target = Control.TargetFor(cell);
            Vector2 destination = target != null ? Control.CombatPosition(cell, target) : Control.DestinationFor(cell);
            if (target != null)
            {
                Vector2 offset = target.Position - cell.Position;
                float range = cell.MeleeRangeAgainst(target);
                if (offset.sqrMagnitude <= range * range && ClearAcross(cell.Position, target.Position))
                {
                    Face(cell, offset);
                    if (cell.Cooldown == 0f)
                    {
                        if (cell.Cleaves)
                            StrikeArc(cell, cell.AiRange, cell.AiDamage);
                        else
                            Hit(target, cell.AiDamage);
                        cell.Cooldown = cell.AttackCooldown;
                    }
                    Defense.EndApproach(cell);
                    return;
                }
            }

            ArenaLine.Gate gate = target == null ? cell.PointAssignment == 0 ? ArenaLine.Gate.Left : ArenaLine.Gate.Right :
                ArenaLine.FastestGate(cell.Position, destination, points: true);
            Vector2 route = target != null && ArenaLine.ClearAcross(cell.Position, destination, cell.BodyRadius, points: true) ?
                destination : ArenaLine.Route(cell.Position, destination, cell.BodyRadius, gate, points: true);
            Vector2 next = Defense.Steer(cell, target, route);
            Face(cell, (cell.SwarmInvader || target == null ? next : destination) - cell.Position);
            float speed = cell.SwarmInvader && target != null ? SwarmPursuitSpeed : cell.AiSpeed;
            MoveToward(cell, next, speed * delta);
        }

        private void AdvanceInvader(Cell cell, Vector2 destination, Cell target, float delta)
        {
            Vector2 route = ArenaLine.Route(cell.Position, destination, cell.BodyRadius, cell.RouteGate);
            Vector2 next = Defense.Steer(cell, target, route);
            if (target == null)
                Face(cell, next - cell.Position);
            MoveToward(cell, next, cell.AiSpeed * delta);
        }

        private static void StartSprint(Cell cell)
        {
            if (cell.Kind == CellKind.Neutrophil && cell.SprintRecharge <= 0.0001f)
            {
                cell.SprintRemaining = SprintDuration;
                cell.SprintRecharge = SprintCooldown;
            }
        }

        private static float MovementDistance(Cell cell, float speed, float delta)
        {
            float boostedTime = Mathf.Min(cell.SprintRemaining, delta);
            return speed * (delta + boostedTime * (SprintMultiplier - 1f));
        }

        internal static bool InsideTissue(Cell cell) =>
            (Site - cell.Position).sqrMagnitude <= SiteRadius * SiteRadius;

        private bool InsideObjective(Cell cell) =>
            (Objective - cell.Position).sqrMagnitude <= SiteRadius * SiteRadius;

        private bool CapturesObjective(Cell cell) => cell.Defender == (ObjectiveMode == Mission.Take);

        private void MoveToward(Cell cell, Vector2 destination, float distance) =>
            Move(cell, Vector2.ClampMagnitude(destination - cell.Position, distance));

        private static void Face(Cell cell, Vector2 direction)
        {
            if (direction.sqrMagnitude > 0.0025f)
                cell.Facing = direction.normalized;
        }

        private bool StrikeArc(Cell cell, float range, float damage)
        {
            float minDot = Mathf.Cos(cell.SwingHalfAngle * Mathf.Deg2Rad);
            Cell nearest = null;
            float best = float.NegativeInfinity;
            bool connected = false;
            foreach (Cell target in Cells)
            {
                if (!target.Alive || target.Defender)
                    continue;

                Vector2 offset = target.Position - cell.Position;
                float alignment = Vector2.Dot(cell.Facing, offset.normalized);
                if (offset.sqrMagnitude > range * range || alignment < minDot ||
                    !ClearAcross(cell.Position, target.Position))
                    continue;

                if (cell.Cleaves)
                {
                    Hit(target, damage);
                    connected = true;
                }
                else
                {
                    float score = alignment - offset.sqrMagnitude * 0.025f;
                    if (score > best)
                    {
                        nearest = target;
                        best = score;
                    }
                }
            }
            if (nearest != null)
            {
                Face(cell, nearest.Position - cell.Position);
                Hit(nearest, damage);
                return true;
            }
            return connected;
        }

        private static void Hit(Cell cell, float damage)
        {
            cell.Health = Mathf.Max(0f, cell.Health - damage);
            cell.Flash = 0.13f;
        }

        private Cell ClosestDefender(Vector2 position, Cell attacker = null)
        {
            Cell closest = null;
            float best = float.PositiveInfinity;
            foreach (Cell cell in Cells)
            {
                if (!cell.Alive || !cell.Defender)
                    continue;

                float distance = (cell.Position - position).sqrMagnitude;
                if (attacker != null)
                {
                    float reach = attacker.MeleeRangeAgainst(cell);
                    if (distance > reach * reach || !ClearAcross(position, cell.Position))
                        continue;
                }
                if (distance < best)
                {
                    closest = cell;
                    best = distance;
                }
            }

            return closest;
        }

        private void ResolveContacts(int passes)
        {
            for (int pass = 0; pass < passes; pass++)
            {
                bool moved = false;
                for (int i = 0; i < Cells.Count; i++)
                {
                    Cell first = Cells[i];
                    if (!first.Alive)
                        continue;

                    for (int j = i + 1; j < Cells.Count; j++)
                    {
                        Cell second = Cells[j];
                        if (!second.Alive)
                            continue;

                        Vector2 offset = first.Position - second.Position;
                        float minDistance = first.BodyRadius + second.BodyRadius;
                        float correctionThreshold = minDistance - ContactTolerance;
                        float squaredDistance = offset.sqrMagnitude;
                        if (squaredDistance >= correctionThreshold * correctionThreshold)
                            continue;

                        float distance = Mathf.Sqrt(squaredDistance);
                        Vector2 direction = distance > 0.0001f ? offset / distance : Vector2.right;
                        Vector2 push = direction * ((minDistance - distance) * 0.5f);
                        Move(first, push);
                        Move(second, -push);
                        moved = true;
                    }
                }

                if (!moved)
                    return;
            }
        }

        private void Move(Cell cell, Vector2 delta)
        {
            Vector2 position = cell.Position + delta;
            Vector2 bounded = new(
                Mathf.Clamp(position.x, -ArenaHalfSize, ArenaHalfSize),
                Mathf.Clamp(position.y, -ArenaHalfSize, ArenaHalfSize));
            cell.Position = ArenaLine.Move(cell.Position, bounded, cell.BodyRadius, Control != null);
        }

        private bool ClearAcross(Vector2 from, Vector2 to) => ArenaLine.ClearAcross(from, to, points: Control != null);

        private void ResolvePointBattle()
        {
            Defenders = 0;
            Enemies = 0;
            foreach (Cell cell in Cells)
            {
                if (!cell.Alive)
                    continue;
                if (cell.Defender)
                    Defenders++;
                else
                    Enemies++;
            }
            if (Control.Winner == ControlPointBattle.Side.Allies)
                Result = Outcome.PointsHeld;
            else if (Control.Winner == ControlPointBattle.Side.Invaders)
                Result = Outcome.PointsLost;
        }

        private void ResolveObjective()
        {
            Defenders = 0;
            Enemies = 0;
            bool allyInRing = false;
            bool invaderInRing = false;
            double longestStay = 0d;
            foreach (Cell cell in Cells)
            {
                bool inside = cell.Alive && InsideObjective(cell);
                if (CapturesObjective(cell) && !inside)
                    cell.TimeInTissue = 0d;

                if (!cell.Alive)
                    continue;

                if (cell.Defender)
                {
                    Defenders++;
                    allyInRing |= inside;
                }
                else
                {
                    Enemies++;
                    invaderInRing |= inside;
                }
                if (cell.TimeInTissue > longestStay)
                    longestStay = cell.TimeInTissue;
            }

            Contested = ObjectiveMode == Mission.Take && allyInRing && invaderInRing;
            if (ObjectiveMode == Mission.Take && invaderInRing)
            {
                longestStay = 0d;
                foreach (Cell cell in Cells)
                    if (cell.Defender)
                        cell.TimeInTissue = 0d;
            }

            // Allow for rounding in Unity's float fixed timestep at the three-second boundary.
            if (longestStay >= InfectionTime - 0.000001d)
            {
                CaptureProgress = InfectionTime;
                Result = ObjectiveMode == Mission.Take ? Outcome.Taken : Outcome.Infected;
            }
            else
            {
                CaptureProgress = (float)longestStay;
                if (ObjectiveMode == Mission.Take && Defenders == 0)
                    Result = Outcome.Repelled;
                else if (ObjectiveMode == Mission.Hold && Enemies == 0)
                    Result = Outcome.Cleared;
            }
        }
    }
}
