using System.Collections.Generic;
using UnityEngine;
using Gate = Endogenous.ArenaLine.Gate;

namespace Endogenous
{
    internal sealed class InvaderOrders
    {
        private readonly List<Battle.Cell> cells;
        private float elapsed;

        internal InvaderOrders(List<Battle.Cell> cells)
        {
            this.cells = cells;
        }

        internal void Update(float delta) => elapsed += delta;

        internal Battle.Cell Engage(Battle.Cell invader)
        {
            if (invader.Position.y <= ArenaLine.Crossing)
            {
                invader.AssaultTarget = null;
                return null;
            }

            Battle.Cell current = invader.AssaultTarget;
            bool eligible = current != null && current.Alive &&
                (current.Position - invader.Position).sqrMagnitude <= 4.4f * 4.4f &&
                ArenaLine.ClearAcross(invader.Position, current.Position);
            if (elapsed < invader.ReviewAssaultAfter && (current == null || eligible))
                return current;

            invader.ReviewAssaultAfter = elapsed + invader.TargetReviewInterval;
            invader.AssaultTarget = eligible ? current : FindBlocker(invader);
            if (invader.AssaultTarget == null)
                ChooseGate(invader);
            return invader.AssaultTarget;
        }

        internal Battle.Cell Defend(Battle.Cell invader)
        {
            Battle.Cell current = invader.AssaultTarget;
            bool eligible = current != null && CanDefendAgainst(invader, current, 5.0f);
            if (elapsed < invader.ReviewAssaultAfter && (current == null || eligible))
                return current;

            invader.ReviewAssaultAfter = elapsed + invader.TargetReviewInterval;
            Battle.Cell closest = eligible ? current : null;
            float best = eligible ? (current.Position - invader.Position).sqrMagnitude * 0.64f : float.PositiveInfinity;
            foreach (Battle.Cell defender in cells)
            {
                if (defender == current || !CanDefendAgainst(invader, defender, 4.4f))
                    continue;

                float distance = (defender.Position - invader.Position).sqrMagnitude;
                if (distance < best)
                {
                    best = distance;
                    closest = defender;
                }
            }
            invader.AssaultTarget = closest;
            return closest;
        }

        private static bool CanDefendAgainst(Battle.Cell invader, Battle.Cell defender, float range) =>
            defender.Defender && defender.Alive && defender.Position.y >= ArenaLine.Crossing - 1.3f &&
            ArenaLine.ClearAcross(invader.Position, defender.Position) &&
            (defender.Position - invader.Position).sqrMagnitude <= range * range &&
            ((defender.Position - invader.GuardPost).sqrMagnitude < 5.5f * 5.5f ||
                (defender.Position - Battle.RidgeSite).sqrMagnitude <= Battle.SiteRadius * Battle.SiteRadius);

        private Battle.Cell FindBlocker(Battle.Cell invader)
        {
            if (invader.Position.y > ArenaLine.Crossing + 5.5f)
                return null;

            Battle.Cell closest = null;
            float best = 3.2f * 3.2f;
            foreach (Battle.Cell defender in cells)
            {
                if (!defender.Defender || !defender.Alive || defender.Position.y < ArenaLine.Crossing - 1.35f ||
                    !ArenaLine.ClearAcross(invader.Position, defender.Position))
                    continue;

                float distance = (defender.Position - invader.Position).sqrMagnitude;
                if (distance < best && FightersOn(defender) < 2)
                {
                    closest = defender;
                    best = distance;
                }
            }
            return closest;
        }

        private int FightersOn(Battle.Cell defender)
        {
            int count = 0;
            foreach (Battle.Cell cell in cells)
                if (cell.Alive && cell.AssaultTarget == defender)
                    count++;
            return count;
        }

        private void ChooseGate(Battle.Cell invader)
        {
            if (invader.RouteGate != Gate.None && invader.Position.y < ArenaLine.Crossing + 2.1f &&
                Mathf.Abs(invader.Position.x - ArenaLine.GateX(invader.RouteGate)) < ArenaLine.GapWidth * 0.5f)
                return;

            float left = GateCost(invader, Gate.Left);
            float right = GateCost(invader, Gate.Right);
            invader.RouteGate = left <= right ? Gate.Left : Gate.Right;
        }

        private float GateCost(Battle.Cell invader, Gate gate)
        {
            var opening = new Vector2(ArenaLine.GateX(gate), ArenaLine.Crossing);
            float cost = Vector2.Distance(invader.Position, opening);
            if (invader.RouteGate == gate)
                cost -= 1.35f;

            if ((invader.Position - opening).sqrMagnitude > 10f * 10f)
                return cost;
            foreach (Battle.Cell cell in cells)
            {
                if (!cell.Alive || cell == invader || (cell.Position - opening).sqrMagnitude > 3.4f * 3.4f)
                    continue;
                if (cell.Defender)
                    cost += cell.Health / cell.MaxHealth * 0.85f;
                else if (cell.RouteGate == gate && cell.Position.y > ArenaLine.Crossing)
                    cost += 0.23f;
            }
            return cost;
        }
    }
}
