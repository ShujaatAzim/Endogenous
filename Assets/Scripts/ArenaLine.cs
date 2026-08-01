using UnityEngine;

namespace Endogenous
{
    internal static class ArenaLine
    {
        internal const float Depth = 0.76f;
        internal const float Crossing = 2.2f;
        internal const float GapWidth = 4.4f;
        internal const float GateOffset = 4.6f;
        private const float Clearance = 0.04f;

        internal enum Gate { None, Left, Right }

        internal static readonly Vector2[] Walls =
        {
            new(-Battle.ArenaHalfSize - 0.8f, -GateOffset - GapWidth * 0.5f),
            new(-GateOffset + GapWidth * 0.5f, GateOffset - GapWidth * 0.5f),
            new(GateOffset + GapWidth * 0.5f, Battle.ArenaHalfSize + 0.8f)
        };
        internal const float PointGateOffset = 6.1f;
        internal const float OpenGap = 8.2f;
        internal const float NarrowGap = 4.6f;
        internal static readonly Vector2[] PointWalls =
        {
            new(-Battle.ArenaHalfSize - 0.8f, -PointGateOffset - OpenGap * 0.5f),
            new(-PointGateOffset + OpenGap * 0.5f, PointGateOffset - NarrowGap * 0.5f),
            new(PointGateOffset + NarrowGap * 0.5f, Battle.ArenaHalfSize + 0.8f)
        };

        internal static float GateX(Gate gate, bool points = false) => (gate == Gate.Left ? -1f : 1f) * (points ? PointGateOffset : GateOffset);
        internal static Gate NearGate(Vector2 position) => position.x < 0f ? Gate.Left : Gate.Right;

        internal static Gate FastestGate(Vector2 from, Vector2 to, bool points = false)
        {
            if ((from.y < Crossing) == (to.y < Crossing))
                return Gate.None;

            return ThroughGate(from, to, Gate.Left, points) <= ThroughGate(from, to, Gate.Right, points) ? Gate.Left : Gate.Right;
        }

        internal static float RouteDistance(Vector2 from, Vector2 to, float radius)
        {
            if (ClearAcross(from, to, radius))
                return Vector2.Distance(from, to);

            return Mathf.Min(ThroughGate(from, to, Gate.Left), ThroughGate(from, to, Gate.Right));
        }

        private static float ThroughGate(Vector2 from, Vector2 to, Gate gate, bool points = false)
        {
            var entry = new Vector2(GateX(gate, points), Crossing);
            return Vector2.Distance(from, entry) + Vector2.Distance(entry, to);
        }

        internal static bool ClearAcross(Vector2 from, Vector2 to, float radius = 0f, bool points = false)
        {
            if ((from.y < Crossing) == (to.y < Crossing))
                return true;

            float x = Mathf.Lerp(from.x, to.x, (Crossing - from.y) / (to.y - from.y));
            Gate gate = x < 0f ? Gate.Left : Gate.Right;
            return Mathf.Abs(x - GateX(gate, points)) <= Width(gate, points) * 0.5f - radius;
        }

        private static float Width(Gate gate, bool points) => points ? gate == Gate.Left ? OpenGap : NarrowGap : GapWidth;

        internal static Vector2 Route(Vector2 from, Vector2 destination, float radius, Gate gate, bool points = false)
        {
            if ((from.y < Crossing) == (destination.y < Crossing))
                return destination;

            if (gate == Gate.None)
                gate = NearGate(new Vector2((from.x + destination.x) * 0.5f, 0f));
            float gateX = GateX(gate, points);
            float padding = Depth * 0.5f + radius + Clearance;
            float side = from.y < Crossing ? -1f : 1f;
            float laneWidth = Width(gate, points) * 0.5f - radius - Clearance;
            if (Mathf.Abs(from.x - gateX) > laneWidth)
            {
                float entryX = gateX + Mathf.Clamp((from.x - gateX) * 0.44f, -laneWidth * 0.9f, laneWidth * 0.9f);
                return new Vector2(entryX, Crossing + side * padding);
            }
            return new Vector2(from.x, Crossing - side * padding);
        }

        internal static Vector2 Move(Vector2 position, Vector2 destination, float radius, bool points = false)
        {
            float x = destination.x;
            float halfDepth = Depth * 0.5f + radius;
            float bottom = Crossing - halfDepth;
            float top = Crossing + halfDepth;
            Vector2[] walls = points ? PointWalls : Walls;
            if (position.y > bottom && position.y < top)
            {
                foreach (Vector2 wall in walls)
                    x = ClampCrossing(position.x, x, wall.x - radius, wall.y + radius);
            }

            float y = destination.y;
            foreach (Vector2 wall in walls)
            {
                if (x > wall.x - radius && x < wall.y + radius)
                    y = ClampCrossing(position.y, y, bottom, top);
            }

            return new Vector2(x, y);
        }

        private static float ClampCrossing(float start, float end, float minimum, float maximum)
        {
            if (start <= minimum && end > minimum)
                return minimum;
            if (start >= maximum && end < maximum)
                return maximum;
            return end;
        }
    }
}
