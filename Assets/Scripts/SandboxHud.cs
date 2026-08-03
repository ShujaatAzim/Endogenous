using UnityEngine;

namespace Endogenous
{
    internal static class SandboxHud
    {
        private static readonly Color PanelColor = new(0.075f, 0.055f, 0.11f);
        private static readonly Color TextColor = new(0.87f, 0.85f, 0.92f);
        private static readonly Color AccentColor = new(0.75f, 1f, 0.42f);
        private static readonly Color InfectionColor = new(1f, 0.51f, 0.36f);
        private static readonly Color TissueColor = new(1f, 0.82f, 0.55f);
        private static GUIStyle heading;
        private static GUIStyle body;
        private static GUIStyle arrow;

        internal static Rect QuitButtonBounds => new(Screen.width - 92f, 16f, 76f, 29f);

        internal static void Draw(Battle battle, Vector2 objectiveDirection, bool waitingToStart, bool handoff)
        {
            if (heading == null)
            {
                heading = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold, padding = new RectOffset() };
                body = new GUIStyle(GUI.skin.label) { fontSize = 14, padding = new RectOffset() };
                arrow = new GUIStyle(body) { alignment = TextAnchor.MiddleCenter };
            }

            float width = Mathf.Min(Screen.width - 32f, 390f);
            Battle.Cell controlled = battle.Controlled;
            bool taking = battle.ObjectiveMode == Battle.Mission.Take;
            bool points = battle.Control != null;
            bool hasSprint = controlled?.Kind == Battle.CellKind.Neutrophil && controlled.Alive;
            var status = new Rect(16f, 16f, width, (hasSprint ? 178f : 154f) + (points ? 28f : 0f));
            Fill(status, PanelColor);
            if (points)
            {
                DrawControlStatus(battle.Control, status);
            }
            else
            {
                Label(status, 10f, taking ? "Take the ridge" : "Hold the ridge", heading, TextColor);
                Label(status, 39f, taking ? "Clear the ring and hold it for 3s." : "Eliminate invaders before they hold the tissue for 3s.", body, TextColor);
                float shownProgress = Mathf.Floor(battle.CaptureProgress * 10f) / 10f;
                string suffix = battle.Defense.Objective.Current switch
                {
                    TeamObjective.Priority.PreventLoss => "     Allies returning",
                    TeamObjective.Priority.SecureWin => "     Allies securing ridge",
                    _ => ""
                };
                if (battle.Contested)
                    suffix = "     Contested";
                Color progressColor = taking && !battle.Contested ? AccentColor : InfectionColor;
                Label(status, 63f, $"{(taking ? "Capture" : "Infection")}  {shownProgress:0.0} / {Battle.InfectionTime:0}s{suffix}", body,
                    shownProgress > 0f || battle.Contested ? progressColor : TextColor);
                Fill(new Rect(status.x + 12f, status.y + 88f, width - 24f, 5f), new Color(0.28f, 0.22f, 0.32f));
                Fill(new Rect(status.x + 12f, status.y + 88f, (width - 24f) * battle.CaptureProgress / Battle.InfectionTime, 5f), progressColor);
            }
            float extra = points ? 28f : 0f;
            Label(status, 103f + extra, $"Allies {battle.Defenders}     Invaders {battle.Enemies}", body, TextColor);

            string cellReadout = battle.Spectating ? "Spectating" : "No defender controlled";
            if (controlled != null && controlled.Alive)
                cellReadout = $"{controlled.Kind}     {Mathf.CeilToInt(controlled.Health)} / {controlled.MaxHealth:0} HP";
            else if (battle.AwaitingHandoff)
                cellReadout = points ? "Choose a redeployment point" : battle.Defenders > 0 ? "Choose a living ally" : "No surviving allies";
            Label(status, 126f + extra, cellReadout, body, AccentColor);
            if (hasSprint)
            {
                string sprint = controlled.SprintRemaining > 0.0001f ? "Sprinting" : controlled.SprintRecharge > 0.0001f
                    ? $"Sprint recharging · {Mathf.CeilToInt(controlled.SprintRecharge)}s" : "Shift · Sprint ready";
                Label(status, 150f + extra, sprint, body, TextColor);
            }

            var controls = new Rect(16f, Screen.height - 111f, Mathf.Min(Screen.width - 32f, 520f), 95f);
            Fill(controls, PanelColor);
            Label(controls, 5f, "W/S Forward & back     Q/E Strafe     A/D Rotate camera", body, TextColor);
            string attackHelp = controlled?.Kind == Battle.CellKind.Macrophage
                ? "LMB Wide cleave     Scroll Zoom" : "LMB Single strike     Shift Sprint (Neutrophil)     Scroll Zoom";
            Label(controls, 26f, attackHelp, body, TextColor);
            Label(controls, 47f, points ? "R Replay     V Spectate     M Switch mission" :
                "R Restart     V Spectate     1–4 Battle size     M Switch mission", body, TextColor);
            string pattern = battle.Pattern switch
            {
                Battle.EntryPattern.LeftHeavy => taking ? "Left-heavy defense" : "Left-heavy push",
                Battle.EntryPattern.RightFlank => taking ? "Deep right defense" : "Early right flank",
                _ => taking ? "Split defense" : "Split advance"
            };
            if (!points)
                Label(controls, 68f, $"B Change formation     {pattern}", body, AccentColor);

            if (!points && battle.Result == Battle.Outcome.Fighting && objectiveDirection != Vector2.zero)
                DrawObjectiveMarker(objectiveDirection, taking ? "Ridge" : "Tissue",
                    battle.CaptureProgress > 0f || battle.Contested, waitingToStart || handoff);

            if (GUI.Button(QuitButtonBounds, "Quit"))
            {
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            }

            if (waitingToStart)
                Notice("Enter to start");
            else if (battle.Result != Battle.Outcome.Fighting)
            {
                string result = battle.Result switch
                {
                    Battle.Outcome.Cleared => "Invaders eliminated",
                    Battle.Outcome.Taken => "Ridge captured",
                    Battle.Outcome.Repelled => "Assault repelled",
                    Battle.Outcome.PointsHeld => "Both points secured",
                    Battle.Outcome.PointsLost => "Invaders secured both points",
                    _ => "Tissue infected"
                };
                Notice($"{result}  •  R to replay",
                    battle.Result is Battle.Outcome.Infected or Battle.Outcome.Repelled or Battle.Outcome.PointsLost ? InfectionColor : AccentColor);
            }
            else if (handoff)
                Notice(points ? "Redeployed" : "Control transferred");
        }

        private static void DrawControlStatus(ControlPointBattle control, Rect status)
        {
            Label(status, 10f, "Control both outposts", heading, TextColor);
            arrow.normal.textColor = SideColor(control.ScoringSide);
            GUI.Label(new Rect(status.xMax - 126f, status.y + 13f, 112f, 22f),
                control.ScoringSide == ControlPointBattle.Side.Neutral ? "Score paused" : "Scoring time", arrow);
            for (int i = 0; i < ControlPointBattle.PointCount; i++)
            {
                var point = control.Points[i];
                string state = point.Contested ? "Contested" : point.Capturing != ControlPointBattle.Side.Neutral
                    ? $"{point.Capturing} capturing" : point.Owner.ToString();
                float y = 40f + i * 26f;
                Label(status, y, $"{point.Name}    {state}", body, SideColor(point.Owner));
                if (point.Progress > 0f)
                    Fill(new Rect(status.x + 12f, status.y + y + 20f,
                        (status.width - 24f) * point.Progress / ControlPointBattle.CaptureTime, 3f), SideColor(point.Capturing));
            }

            float laneWidth = (status.width - 34f) * 0.5f;
            DrawHoldScore(control, ControlPointBattle.Side.Allies, control.AlliedHoldTime, status.x + 12f, status.y + 94f, laneWidth);
            DrawHoldScore(control, ControlPointBattle.Side.Invaders, control.InvaderHoldTime,
                status.x + laneWidth + 22f, status.y + 94f, laneWidth);
        }

        private static void DrawHoldScore(ControlPointBattle control, ControlPointBattle.Side side, float total,
            float x, float y, float width)
        {
            Color color = SideColor(side);
            body.normal.textColor = control.ScoringSide == side ? color : TextColor;
            GUI.Label(new Rect(x, y, width, 22f), $"{side}  {total:0.0} / {ControlPointBattle.VictoryHold:0}s", body);
            var track = new Rect(x, y + 21f, width, 4f);
            Fill(track, new Color(0.28f, 0.22f, 0.32f));
            if (total > 0f)
                Fill(new Rect(track.x, track.y, width * total / ControlPointBattle.VictoryHold, track.height), color);
        }

        private static Color SideColor(ControlPointBattle.Side side) => side switch
        {
            ControlPointBattle.Side.Allies => new Color(0.48f, 0.84f, 0.99f),
            ControlPointBattle.Side.Invaders => InfectionColor,
            _ => TextColor
        };

        internal static int RedeployChoice(Battle battle, Vector2 pointer)
        {
            Rect panel = RedeployPanel();
            for (int i = 0; i <= ControlPointBattle.BaseSpawn; i++)
                if (RedeploySpawnButton(panel, i).Contains(pointer) && battle.CanRedeployAt(i))
                    return i;
            return -1;
        }

        internal static void DrawRedeploy(Battle battle, Vector2 pointer)
        {
            Rect panel = RedeployPanel();
            Fill(panel, PanelColor);
            Label(panel, 9f, "Redeploy", heading, AccentColor);
            Label(panel, 35f, battle.RedeployWait > 0f ? $"Ready in {Mathf.CeilToInt(battle.RedeployWait)}s" :
                "Choose your spawn point.", body, TextColor);

            for (int i = 0; i <= ControlPointBattle.BaseSpawn; i++)
            {
                var point = i < ControlPointBattle.PointCount ? battle.Control.Points[i] : null;
                string label = point == null ? "Allied base" : point.CanSpawn(ControlPointBattle.Side.Allies) ? point.Name :
                    $"{point.Name}  ·  {(point.Owner == ControlPointBattle.Side.Allies ? "under attack" : "not held")}";
                RosterButton(RedeploySpawnButton(panel, i), label, battle.CanRedeployAt(i), pointer);
            }
        }

        private static Rect RedeployPanel()
        {
            const float height = 184f;
            float width = Mathf.Min(365f, Screen.width - 32f);
            return new Rect((Screen.width - width) * 0.5f, (Screen.height - height) * 0.5f, width, height);
        }

        private static Rect RedeploySpawnButton(Rect panel, int index) =>
            new(panel.x + 12f, panel.y + 65f + 34f * index, panel.width - 24f, 30f);

        internal static void DrawWorldLabel(string label, Vector3 viewport, Color? color = null)
        {
            if (body == null || viewport.z <= 0f || viewport.x < 0.08f || viewport.x > 0.92f ||
                viewport.y < 0.13f || viewport.y > 0.90f)
                return;

            float x = viewport.x * Screen.width;
            float y = (1f - viewport.y) * Screen.height;
            var panel = new Rect(x - 86f, y - 19f, 172f, 21f);
            Fill(panel, PanelColor);
            arrow.normal.textColor = color ?? TissueColor;
            GUI.Label(panel, label, arrow);
        }

        internal static void DrawCellHealth(Vector3 viewport, float health, bool allied, bool controlled, float visibility)
        {
            float opacity = visibility * (health >= 0.999f && !controlled ? 0.48f : 0.87f);
            float width = Mathf.Lerp(20f, controlled ? 34f : 30f, visibility);
            float x = viewport.x * Screen.width;
            float y = (1f - viewport.y) * Screen.height;
            var track = new Rect(x - width * 0.5f, y - 2f, width, controlled ? 4f : 3f);
            Fill(track, new Color(0.08f, 0.04f, 0.10f, opacity));

            Color color = allied ? new Color(0.42f, 0.82f, 0.91f, opacity) : new Color(0.98f, 0.43f, 0.39f, opacity);
            float filled = Mathf.Max(0f, (track.width - 2f) * health);
            Fill(new Rect(track.x + 1f, track.y + 1f, filled, track.height - 2f), color);
        }

        internal static int RosterChoice(Battle battle, Vector2 pointer, ref int page)
        {
            var layout = new RosterLayout(battle.DefenderSlots, page);
            page = layout.Page;
            if (layout.Page > 0 && layout.Previous.Contains(pointer))
                page--;
            else if (layout.Page < layout.LastPage && layout.Next.Contains(pointer))
                page++;
            else
                for (int i = layout.First; i < layout.End; i++)
                    if (battle.Cells[i].Alive && layout.Slot(i).Contains(pointer))
                        return i;

            return -1;
        }

        internal static void DrawRoster(Battle battle, int page, Vector2 pointer)
        {
            var layout = new RosterLayout(battle.DefenderSlots, page);
            Fill(layout.Panel, PanelColor);
            Label(layout.Panel, 9f, "Choose a living ally", heading, AccentColor);
            Label(layout.Panel, 34f, "The battle continues while you choose.", body, TextColor);

            for (int i = layout.First; i < layout.End; i++)
            {
                Battle.Cell cell = battle.Cells[i];
                string state = cell.Alive ? $"{Mathf.CeilToInt(cell.Health)} HP" : "Fallen";
                RosterButton(layout.Slot(i), $"{cell.Kind} {i + 1:00}    {state}", cell.Alive, pointer);
            }

            if (layout.LastPage > 0)
            {
                RosterButton(layout.Previous, "Previous", layout.Page > 0, pointer);
                RosterButton(layout.Next, "Next", layout.Page < layout.LastPage, pointer);
                arrow.normal.textColor = TextColor;
                GUI.Label(new Rect(layout.Panel.center.x - 30f, layout.Next.y, 60f, 25f),
                    $"{layout.Page + 1} / {layout.LastPage + 1}", arrow);
            }
        }

        private static void RosterButton(Rect bounds, string text, bool active, Vector2 pointer)
        {
            Color color = active && bounds.Contains(pointer) ? new Color(0.22f, 0.28f, 0.41f)
                : new Color(0.15f, 0.12f, 0.21f);
            Fill(bounds, color);
            body.normal.textColor = active ? TextColor : new Color(0.48f, 0.45f, 0.53f);
            GUI.Label(new Rect(bounds.x + 7f, bounds.y + 4f, bounds.width - 10f, 21f), text, body);
        }

        internal readonly struct RosterLayout
        {
            private const int RowHeight = 33;
            private const int HeaderHeight = 64;
            private readonly int columns;
            private readonly float columnWidth;
            internal readonly int Page;
            internal readonly int LastPage;
            internal readonly int First;
            internal readonly int End;
            internal readonly Rect Panel;
            internal readonly Rect Previous;
            internal readonly Rect Next;

            internal RosterLayout(int slots, int page)
            {
                float width = Mathf.Min(436f, Screen.width - 32f);
                columns = width >= 340f ? 2 : 1;
                columnWidth = (width - 24f) / columns;
                int totalRows = (slots + columns - 1) / columns;
                int rows = Mathf.Clamp((Screen.height - 190) / RowHeight, 1, totalRows);
                int slotsPerPage = rows * columns;
                LastPage = (slots - 1) / slotsPerPage;
                Page = Mathf.Clamp(page, 0, LastPage);
                First = Page * slotsPerPage;
                End = Mathf.Min(First + slotsPerPage, slots);
                float height = HeaderHeight + rows * RowHeight + (LastPage > 0 ? 40f : 8f);
                Panel = new Rect((Screen.width - width) * 0.5f, (Screen.height - height) * 0.5f, width, height);
                float y = Panel.y + HeaderHeight + rows * RowHeight + 3f;
                Previous = new Rect(Panel.x + 12f, y, 84f, 25f);
                Next = new Rect(Panel.xMax - 96f, y, 84f, 25f);
            }

            internal Rect Slot(int index)
            {
                int slot = index - First;
                return new Rect(Panel.x + 12f + slot % columns * columnWidth,
                    Panel.y + HeaderHeight + slot / columns * RowHeight, columnWidth - 4f, 29f);
            }
        }

        internal static void DrawObjectiveMarker(Vector2 direction, string label, bool infecting, bool noticeVisible,
            float stackOffset = 0f)
        {
            Vector2 center = new(Screen.width * 0.5f, Screen.height * 0.5f);
            float horizontalInset = Mathf.Min(64f, center.x * 0.8f);
            float bottomInset = noticeVisible ? Mathf.Max(108f, Screen.height * 0.27f + 20f) : 108f;
            float verticalInset = Mathf.Min(direction.y < 0f ? 188f : bottomInset, center.y * 0.8f);
            float horizontalEdge = (center.x - horizontalInset) / Mathf.Max(0.0001f, Mathf.Abs(direction.x));
            float verticalEdge = (center.y - verticalInset) / Mathf.Max(0.0001f, Mathf.Abs(direction.y));
            Vector2 anchor = center + direction * Mathf.Min(horizontalEdge, verticalEdge);
            var panel = new Rect(anchor.x - 47f, anchor.y - 14f - stackOffset, 94f, 28f);

            Color color = infecting
                ? Color.Lerp(TissueColor, InfectionColor, 0.65f + 0.35f * Mathf.Cos(Time.unscaledTime * 14f))
                : TissueColor;
            Fill(panel, PanelColor);

            var icon = new Rect(panel.x + 7f, panel.y, 22f, panel.height);
            Matrix4x4 matrix = GUI.matrix;
            float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg + 90f;
            GUIUtility.RotateAroundPivot(angle, icon.center);
            arrow.normal.textColor = color;
            GUI.Label(icon, "▲", arrow);
            GUI.matrix = matrix;

            body.normal.textColor = color;
            GUI.Label(new Rect(panel.x + 34f, panel.y + 5f, 60f, 20f), label, body);
        }

        private static void Notice(string message, Color? color = null)
        {
            float width = Mathf.Min(Screen.width - 32f, 350f);
            var notice = new Rect(Screen.width * 0.5f - width * 0.5f, Screen.height * 0.73f, width, 44f);
            Fill(notice, PanelColor);
            Label(notice, 9f, message, heading, color ?? AccentColor);
        }

        private static void Label(Rect panel, float top, string text, GUIStyle style, Color color)
        {
            style.normal.textColor = color;
            GUI.Label(new Rect(panel.x + 12f, panel.y + top, panel.width - 24f, 28f), text, style);
        }

        private static void Fill(Rect rect, Color color)
        {
            Color previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }
    }
}
