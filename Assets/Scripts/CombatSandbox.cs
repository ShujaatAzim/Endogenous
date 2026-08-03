using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace Endogenous
{
    public sealed class CombatSandbox : MonoBehaviour
    {
        [SerializeField] private Shader litShader;

        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly Color NeutrophilColor = new(0.16f, 0.72f, 0.88f);
        private static readonly Color MacrophageColor = new(0.67f, 0.40f, 0.94f);
        private static readonly Color EnemyColor = new(0.89f, 0.28f, 0.20f);
        private static readonly Color ControlColor = new(0.75f, 1f, 0.42f);
        private static readonly Color SiteRimColor = new(0.90f, 0.65f, 0.42f);
        private static readonly Color InfectionColor = new(1f, 0.40f, 0.24f);
        private static readonly Vector3 ShoulderOffset = new(0.95f, 0.76f, 0f);
        private const float HandoffDuration = 1.3f;
        private const float MinDistance = 5.5f;
        private const float DefaultDistance = 6.5f;
        private const float MaxDistance = 10.5f;
        private const float HandoffCutDistance = 3.8f;
        private const float HealthBarRange = 12f;
        private const float HealthBarFadeStart = 8f;

        private readonly List<Renderer> bodies = new();
        private readonly List<Battle.Cell> renderedCells = new();
        private readonly List<Transform> groundDetails = new();
        private readonly List<Mesh> terrainMeshes = new();
        private readonly LineRenderer[] pointRims = new LineRenderer[ControlPointBattle.PointCount];
        private readonly LineRenderer[] pointCaptureArcs = new LineRenderer[ControlPointBattle.PointCount];
        private readonly Renderer[] pointCenters = new Renderer[ControlPointBattle.PointCount];
        private readonly Plane battlefield = new(Vector3.up, Vector3.zero);
        private MaterialPropertyBlock properties;
        private Battle battle;
        private Transform stage;
        private Transform ridgeLayout;
        private Transform pointLayout;
        private Transform cells;
        private Transform marker;
        private LineRenderer handoffRing;
        private LineRenderer slopeMarker;
        private LineRenderer slopeHandoff;
        private LineRenderer swingArc;
        private Transform reticle;
        private Renderer site;
        private Renderer siteRim;
        private Renderer siteInterior;
        private Material material;
        private Material terrainMaterial;
        private Texture2D terrainTexture;
        private Renderer flatGround;
        private MeshCollider terrainCollider;
        private Camera view;
        private Vector3 focus;
        private Vector3 lookAhead;
        private Vector3 aim;
        private Vector2 moveInput;
        private Vector2 screenPointer;
        private int rosterPage;
        private bool waitingToStart = true;
        private bool attackHeld;
        private bool attackQueued;
        private bool sprintQueued;
        private bool suppressAttackClick;
        private bool hasAimPoint;
        private bool aimOnGround;
        private bool cutOnHandoff;
        private float yaw;
        private float zoomDistance = DefaultDistance;
        private float cameraDistance = DefaultDistance;
        private float handoffUntil;
        private float swingUntil;
        private int scale = 1;
        private Battle.EntryPattern pattern;
        private Battle.Mission mission = Battle.Mission.Control;

        private void Awake()
        {
            properties = new MaterialPropertyBlock();
            material = new Material(litShader);
            stage = new GameObject("Tissue arena").transform;
            stage.SetParent(transform, false);

            view = new GameObject("Battle camera").AddComponent<Camera>();
            view.transform.SetParent(stage, false);
            view.clearFlags = CameraClearFlags.SolidColor;
            view.backgroundColor = new Color(0.045f, 0.025f, 0.075f);
            view.fieldOfView = 54f;
            view.farClipPlane = 110f;

            var light = new GameObject("Key light").AddComponent<Light>();
            light.transform.SetParent(stage, false);
            light.transform.rotation = Quaternion.Euler(48f, -35f, 0f);
            light.type = LightType.Directional;
            light.intensity = 1.6f;
            light.color = new Color(1f, 0.88f, 0.83f);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.52f, 0.43f, 0.58f);

            flatGround = MakeShape("Tissue", PrimitiveType.Cube, stage, new Vector3(0f, -0.36f, 0f),
                new Vector3(43f, 0.7f, 43f), new Color(0.27f, 0.15f, 0.27f));
            Color rim = new(0.42f, 0.22f, 0.37f);
            for (int side = -1; side <= 1; side += 2)
            {
                MakeShape("Tissue edge", PrimitiveType.Cube, stage, new Vector3(side * 21.2f, 0f, 0f),
                    new Vector3(0.5f, 0.25f, 42.8f), rim);
                MakeShape("Tissue edge", PrimitiveType.Cube, stage, new Vector3(0f, 0f, side * 21.2f),
                    new Vector3(42.8f, 0.25f, 0.5f), rim);
            }

            ridgeLayout = MakeRidges("Ridge mission terrain", ArenaLine.Walls);
            pointLayout = MakeControlTerrain();
            for (int side = -1; side <= 1; side += 2)
            {
                MakeShape("Opening", PrimitiveType.Cube, ridgeLayout, new Vector3(side * ArenaLine.GateOffset, 0.012f, ArenaLine.Crossing),
                    new Vector3(ArenaLine.GapWidth, 0.024f, 0.30f), SiteRimColor);
            }

            float siteDiameter = 2f * Battle.SiteRadius;
            siteRim = MakeShape("Site perimeter", PrimitiveType.Cylinder, ridgeLayout, World(Battle.Site, 0.02f),
                new Vector3(siteDiameter, 0.025f, siteDiameter), SiteRimColor);
            siteInterior = MakeShape("Site interior", PrimitiveType.Cylinder, ridgeLayout, World(Battle.Site, 0.04f),
                new Vector3(siteDiameter - 0.35f, 0.025f, siteDiameter - 0.35f), new Color(0.37f, 0.21f, 0.32f));
            site = MakeShape("Protected tissue", PrimitiveType.Sphere, ridgeLayout, World(Battle.Site, 0.19f),
                new Vector3(1.7f, 0.48f, 1.7f), ControlColor);

            for (int i = 0; i < ControlPointBattle.PointCount; i++)
            {
                float x = ArenaLine.GateX(i == 0 ? ArenaLine.Gate.Left : ArenaLine.Gate.Right, points: true);
                var position = new Vector2(x, ArenaLine.Crossing);
                float diameter = ControlPointBattle.Radius * 2f;
                pointRims[i] = MakeOutpostRing("Outpost boundary", 0.085f, true);
                PositionTerrainRing(pointRims[i], position, ControlPointBattle.Radius);
                pointCaptureArcs[i] = MakeOutpostRing("Capture progress", 0.14f, false);
                MakeOutpostLandmark(position, i == 0);
                pointCenters[i] = MakeShape("Capture area", PrimitiveType.Cylinder, pointLayout, TerrainWorld(position, 0.058f),
                    new Vector3(diameter - 0.25f, 0.02f, diameter - 0.25f), new Color(0.42f, 0.27f, 0.44f));
            }
            MakeBaseMarker(true);
            MakeBaseMarker(false);
            marker = MakeShape("Controlled cell marker", PrimitiveType.Cylinder, stage, Vector3.zero,
                new Vector3(1.8f, 0.033f, 1.8f), ControlColor).transform;
            handoffRing = MakeHandoffRing();
            slopeMarker = MakeHandoffRing();
            slopeMarker.gameObject.name = "Terrain selection ring";
            slopeMarker.useWorldSpace = true;
            slopeMarker.widthMultiplier = 0.13f;
            slopeHandoff = MakeHandoffRing();
            slopeHandoff.gameObject.name = "Terrain control transfer ring";
            slopeHandoff.useWorldSpace = true;
            swingArc = MakeGroundLine("Melee swing");
            reticle = MakeShape("Aim point", PrimitiveType.Sphere, stage, Vector3.zero,
                Vector3.one * 0.25f, new Color(1f, 0.85f, 0.46f)).transform;

            var flecks = new System.Random(42);
            for (int i = 0; i < 80; i++)
            {
                var position = new Vector2(flecks.Next(-20, 21), flecks.Next(-20, 21));
                if ((position - Battle.Site).sqrMagnitude < 18f || (position - Battle.RidgeSite).sqrMagnitude < 18f)
                    continue;

                float size = (float)flecks.NextDouble() * 0.27f + 0.14f;
                groundDetails.Add(MakeShape("Tissue fleck", PrimitiveType.Sphere, stage, World(position, 0.01f),
                    new Vector3(size * 1.6f, 0.07f, size), rim).transform);
            }

            StartMatch();
        }

        private LineRenderer MakeOutpostRing(string label, float width, bool loop)
        {
            LineRenderer line = MakeGroundLine(label);
            line.transform.SetParent(pointLayout, true);
            line.useWorldSpace = true;
            line.loop = loop;
            line.widthMultiplier = width;
            line.positionCount = loop ? 48 : 49;
            line.enabled = loop;
            return line;
        }

        private void MakeOutpostLandmark(Vector2 center, bool openTissue)
        {
            Color color = new(0.63f, 0.43f, 0.55f);
            int count = openTissue ? 3 : 2;
            for (int i = 0; i < count; i++)
            {
                float x = (i - (count - 1) * 0.5f) * 0.55f;
                var position = center + new Vector2(x, ControlPointBattle.Radius + 0.42f);
                float height = openTissue ? (i == 1 ? 0.85f : 0.55f) : 0.72f;
                Vector3 size = openTissue ? new Vector3(0.45f, height, 0.42f) : new Vector3(0.23f, height, 0.68f);
                Renderer landmark = MakeShape(openTissue ? "Tissue bud" : "Channel fold",
                    PrimitiveType.Sphere, pointLayout, TerrainWorld(position, height * 0.3f), size, color);
                if (!openTissue)
                    landmark.transform.rotation = Quaternion.Euler(0f, 0f, i == 0 ? -20f : 20f);
            }
        }

        private Transform MakeControlTerrain()
        {
            var layout = new GameObject("Control point terrain").transform;
            layout.SetParent(stage, false);
            terrainTexture = ControlTerrain.CreateGroundTexture();
            terrainMaterial = new Material(litShader) { mainTexture = terrainTexture };
            Renderer ground = MakeTerrainMesh("Hill and trench", layout, ControlTerrain.CreateGround(), terrainMaterial);
            terrainCollider = ground.gameObject.AddComponent<MeshCollider>();
            terrainCollider.sharedMesh = ground.GetComponent<MeshFilter>().sharedMesh;
            foreach (Vector2 wall in ArenaLine.PointWalls)
            {
                Renderer ridge = MakeTerrainMesh("Ridge segment", layout, ControlTerrain.CreateRidge(wall), material);
                SetColor(ridge, new Color(0.53f, 0.31f, 0.42f));
            }
            return layout;
        }

        private Renderer MakeTerrainMesh(string label, Transform parent, Mesh mesh, Material surface)
        {
            var shape = new GameObject(label);
            shape.transform.SetParent(parent, false);
            shape.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = shape.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = surface;
            terrainMeshes.Add(mesh);
            return renderer;
        }

        private Transform MakeRidges(string label, Vector2[] walls)
        {
            var layout = new GameObject(label).transform;
            layout.SetParent(stage, false);
            foreach (Vector2 wall in walls)
                MakeShape("Ridge segment", PrimitiveType.Cube, layout,
                    new Vector3((wall.x + wall.y) * 0.5f, 0.35f, ArenaLine.Crossing),
                    new Vector3(wall.y - wall.x, 0.7f, ArenaLine.Depth), new Color(0.53f, 0.31f, 0.42f));
            return layout;
        }

        private void MakeBaseMarker(bool allied)
        {
            Vector2 position = ControlPointBattle.BaseFor(allied);
            Color team = allied ? NeutrophilColor : EnemyColor;
            float diameter = 2f * ControlPointBattle.BaseRadius;
            string label = allied ? "Allied base" : "Invader base";
            MakeShape(label, PrimitiveType.Cylinder, pointLayout, World(position, 0.035f),
                new Vector3(diameter, 0.027f, diameter), team);
            MakeShape("Base floor", PrimitiveType.Cylinder, pointLayout, World(position, 0.061f),
                new Vector3(diameter - 0.40f, 0.020f, diameter - 0.40f), Color.Lerp(new Color(0.26f, 0.16f, 0.29f), team, 0.32f));
            var badge = MakeShape("Base marker", PrimitiveType.Cube, pointLayout, World(position, 0.078f),
                new Vector3(1.32f, 0.02f, 1.32f), team);
            badge.transform.rotation = Quaternion.Euler(0f, 45f, 0f);
        }

        private void StartMatch()
        {
            if (cells != null)
            {
                cells.gameObject.SetActive(false);
                Destroy(cells.gameObject);
            }

            cells = new GameObject("Combatants").transform;
            cells.SetParent(stage, false);
            bodies.Clear();
            renderedCells.Clear();

            bool spectating = battle != null && battle.Spectating;
            bool holding = mission == Battle.Mission.Hold;
            battle = mission == Battle.Mission.Control ? new Battle(8, 12, mission: mission) : scale switch
            {
                0 => new Battle(8, holding ? 10 : 8, pattern, mission),
                2 => new Battle(10, 30, pattern, mission, siege: true),
                3 => new Battle(20, holding ? 30 : 20, pattern, mission),
                _ => new Battle(15, holding ? 22 : 15, pattern, mission)
            };
            if (spectating)
                battle.ToggleSpectator();

            bool pointBattle = battle.Control != null;
            flatGround.gameObject.SetActive(!pointBattle);
            ridgeLayout.gameObject.SetActive(!pointBattle);
            pointLayout.gameObject.SetActive(pointBattle);
            foreach (Transform detail in groundDetails)
            {
                Vector3 position = detail.position;
                detail.position = GroundWorld(new Vector2(position.x, position.z), 0.01f);
            }
            site.transform.position = World(battle.Objective, 0.19f);
            siteRim.transform.position = World(battle.Objective, 0.02f);
            siteInterior.transform.position = World(battle.Objective, 0.04f);
            foreach (Battle.Cell cell in battle.Cells)
            {
                bodies.Add(MakeCellBody(cell));
                renderedCells.Add(cell);
            }

            focus = GroundWorld(battle.Controlled?.Position ?? SpectatorFocus());
            lookAhead = Vector3.zero;
            rosterPage = 0;
            suppressAttackClick = sprintQueued = attackQueued = attackHeld = false;
            cutOnHandoff = false;
            handoffUntil = swingUntil = 0f;
            UpdateView(0f);
            UpdateAim();
            SyncVisuals();
        }

        private Renderer MakeCellBody(Battle.Cell cell)
        {
            Vector3 silhouette = cell.BodySize;
            Renderer body = MakeShape(cell.Kind.ToString(), PrimitiveType.Sphere,
                cells, GroundWorld(cell.Position, silhouette.y * 0.5f), silhouette, CellColor(cell));
            body.transform.rotation = Quaternion.LookRotation(World(cell.Facing));
            MakeFace(body.transform);
            if (cell.Kind == Battle.CellKind.Neutrophil)
            {
                Color nucleus = new(0.18f, 0.27f, 0.54f);
                for (int i = -1; i <= 1; i++)
                    MakeFaceFeature(body.transform, "Nuclear lobe",
                        new Vector3(i * 0.16f, 0.43f, -0.13f + Mathf.Abs(i) * 0.11f),
                        new Vector3(0.24f, 0.20f, 0.25f), nucleus);
            }
            else if (cell.Kind == Battle.CellKind.Macrophage)
            {
                Color membrane = Color.Lerp(MacrophageColor, new Color(0.42f, 0.24f, 0.65f), 0.35f);
                MakeFaceFeature(body.transform, "Left membrane fold", new Vector3(-0.39f, -0.11f, 0.13f),
                    new Vector3(0.37f, 0.43f, 0.51f), membrane);
                MakeFaceFeature(body.transform, "Right membrane fold", new Vector3(0.40f, -0.10f, -0.09f),
                    new Vector3(0.41f, 0.48f, 0.57f), membrane);
                MakeFaceFeature(body.transform, "Rear membrane fold", new Vector3(-0.14f, -0.08f, -0.41f),
                    new Vector3(0.48f, 0.45f, 0.40f), membrane);
            }
            return body;
        }

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null)
            {
                if (keyboard.enterKey.wasPressedThisFrame)
                    waitingToStart = false;
                if (keyboard.rKey.wasPressedThisFrame)
                {
                    waitingToStart = false;
                    StartMatch();
                }
                if (keyboard.vKey.wasPressedThisFrame && !battle.AwaitingHandoff)
                {
                    battle.ToggleSpectator();
                    handoffUntil = 0f;
                }
                if (keyboard.bKey.wasPressedThisFrame && battle.Control == null)
                {
                    pattern = pattern switch
                    {
                        Battle.EntryPattern.Split => Battle.EntryPattern.LeftHeavy,
                        Battle.EntryPattern.LeftHeavy => Battle.EntryPattern.RightFlank,
                        _ => Battle.EntryPattern.Split
                    };
                    waitingToStart = true;
                    StartMatch();
                }
                if (keyboard.mKey.wasPressedThisFrame)
                {
                    mission = mission switch
                    {
                        Battle.Mission.Control => Battle.Mission.Hold,
                        Battle.Mission.Hold => Battle.Mission.Take,
                        _ => Battle.Mission.Control
                    };
                    waitingToStart = true;
                    StartMatch();
                }
                if (battle.Control == null && keyboard.digit1Key.wasPressedThisFrame)
                    ChangeScale(0);
                if (battle.Control == null && keyboard.digit2Key.wasPressedThisFrame)
                    ChangeScale(1);
                if (battle.Control == null && keyboard.digit3Key.wasPressedThisFrame)
                    ChangeScale(2);
                if (battle.Control == null && keyboard.digit4Key.wasPressedThisFrame)
                    ChangeScale(3);

                int strafe = (keyboard.eKey.isPressed ? 1 : 0) - (keyboard.qKey.isPressed ? 1 : 0);
                int vertical = (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed ? 1 : 0)
                    - (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed ? 1 : 0);
                moveInput = Vector2.ClampMagnitude(new Vector2(strafe, vertical), 1f);

                int turn = (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed ? 1 : 0)
                    - (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed ? 1 : 0);
                yaw = Mathf.Repeat(yaw + turn * 105f * Time.deltaTime, 360f);
                sprintQueued |= !waitingToStart && IsControlling &&
                    (keyboard.leftShiftKey.wasPressedThisFrame || keyboard.rightShiftKey.wasPressedThisFrame);
            }
            else
            {
                moveInput = Vector2.zero;
            }

            Mouse mouse = Mouse.current;
            attackHeld = false;
            if (mouse != null)
            {
                Vector2 pointer = mouse.position.ReadValue();
                screenPointer = new Vector2(pointer.x, Screen.height - pointer.y);
                if (battle.AwaitingHandoff)
                {
                    if (mouse.leftButton.wasPressedThisFrame)
                    {
                        if (battle.Control != null)
                        {
                            int spawn = SandboxHud.RedeployChoice(battle, screenPointer);
                            if (spawn >= 0)
                                ChooseRedeploy(spawn);
                        }
                        else if (battle.Defenders > 0)
                        {
                            int choice = SandboxHud.RosterChoice(battle, screenPointer, ref rosterPage);
                            if (choice >= 0)
                                ChooseDefender(choice);
                        }
                    }
                }
                else
                {
                    if (!mouse.leftButton.isPressed)
                        suppressAttackClick = false;
                    bool canAttack = IsControlling && !suppressAttackClick && !SandboxHud.QuitButtonBounds.Contains(screenPointer);
                    attackHeld = canAttack && mouse.leftButton.isPressed;
                    attackQueued = !waitingToStart && canAttack && (attackQueued || mouse.leftButton.wasPressedThisFrame);
                    float scroll = Mathf.Clamp(mouse.scroll.ReadValue().y * 0.024f, -3f, 3f);
                    zoomDistance = Mathf.Clamp(zoomDistance - scroll * 0.25f, MinDistance, MaxDistance);
                }
            }
        }

        private void FixedUpdate()
        {
            if (waitingToStart)
                return;

            UpdateAim();
            Vector2 aimPosition = new(aim.x, aim.z);
            Vector3 worldMovement = WorldMovement();
            Battle.Cell before = battle.Controlled;
            Battle.Swing? swing = battle.Step(Time.fixedDeltaTime, new Vector2(worldMovement.x, worldMovement.z),
                aimPosition, hasAimPoint && (attackHeld || attackQueued), sprintQueued, hasAimPoint);
            sprintQueued = attackQueued = false;
            if (swing is Battle.Swing attack)
                ShowSwing(attack);

            if (before != null && battle.AwaitingHandoff)
            {
                rosterPage = 0;
                attackQueued = attackHeld = false;
                handoffUntil = swingUntil = 0f;
                lookAhead = Vector3.zero;
            }
        }

        private void ChooseDefender(int index)
        {
            Battle.Cell fallen = battle.FallenCell;
            if (!battle.TakeControl(index))
                return;

            BeginHandoff(fallen);
        }

        private void ChooseRedeploy(int spawn)
        {
            Battle.Cell fallen = battle.FallenCell;
            if (battle.Redeploy(spawn))
                BeginHandoff(fallen);
        }

        private void BeginHandoff(Battle.Cell fallen)
        {
            cutOnHandoff = (battle.Controlled.Position - fallen.Position).sqrMagnitude
                >= HandoffCutDistance * HandoffCutDistance;
            handoffUntil = Time.time + HandoffDuration;
            suppressAttackClick = true;
            sprintQueued = attackQueued = attackHeld = false;
        }

        private void LateUpdate()
        {
            UpdateView(Time.deltaTime);
            UpdateAim();
            SyncVisuals();
        }

        private Vector3 WorldMovement() => Quaternion.Euler(0f, yaw, 0f) * World(moveInput);

        private void UpdateView(float delta)
        {
            Vector2 target = battle.Controlled?.Position ?? (battle.AwaitingHandoff && battle.Defenders > 0
                ? battle.FallenCell.Position : SpectatorFocus());
            bool transferring = Time.time < handoffUntil;
            Vector3 lead = IsControlling && !waitingToStart && !transferring ? WorldMovement() * 0.55f : Vector3.zero;
            lookAhead = Vector3.Lerp(lookAhead, lead, Damp(4f, delta));
            float followSpeed = transferring ? 16f : 18f;
            focus = Vector3.Lerp(focus, GroundWorld(target) + lookAhead, cutOnHandoff ? 1f : Damp(followSpeed, delta));
            cutOnHandoff = false;

            cameraDistance = Mathf.Lerp(cameraDistance, zoomDistance, Damp(12f, delta));
            Quaternion rotation = Quaternion.Euler(24f, yaw, 0f);
            Vector3 cameraOffset = ShoulderOffset - Vector3.forward * cameraDistance;
            Vector3 position = focus + rotation * cameraOffset;
            if (battle.Control != null)
                position = KeepCameraAboveGround(position);
            view.transform.SetPositionAndRotation(position, rotation);
        }

        private Vector3 KeepCameraAboveGround(Vector3 position)
        {
            Vector3 pivot = focus + Vector3.up * 0.85f;
            Vector3 behind = position - pivot;
            if (terrainCollider.Raycast(new Ray(pivot, behind.normalized), out RaycastHit hit, behind.magnitude))
                position = pivot + behind.normalized * Mathf.Max(0.35f, hit.distance - 0.24f);

            position.y = Mathf.Max(position.y, ControlTerrain.Height(position.x, position.z) + 0.65f);
            return position;
        }

        private Vector2 SpectatorFocus() => mission switch
        {
            Battle.Mission.Control => new Vector2(0f, ArenaLine.Crossing),
            Battle.Mission.Take => Vector2.Lerp(Battle.Site, battle.Objective, 0.65f),
            _ => battle.Objective
        };

        private static float Damp(float speed, float delta) => 1f - Mathf.Exp(-speed * delta);

        private void UpdateAim()
        {
            hasAimPoint = false;
            aimOnGround = false;
            Mouse mouse = Mouse.current;
            if (mouse == null)
                return;

            Ray ray = view.ScreenPointToRay(mouse.position.ReadValue());
            if (TryGroundAim(ray, out Vector3 position))
            {
                aimOnGround = hasAimPoint = true;
                aim = position;
            }
            else if (IsControlling)
            {
                // A cursor above the horizon still supplies a horizontal melee direction.
                Vector3 horizontal = Vector3.ProjectOnPlane(ray.direction, Vector3.up);
                aim = GroundWorld(battle.Controlled.Position) + horizontal * 40f;
                hasAimPoint = true;
            }
        }

        private bool TryGroundAim(Ray ray, out Vector3 position)
        {
            if (battle.Control != null)
            {
                bool hitGround = terrainCollider.Raycast(ray, out RaycastHit hit, view.farClipPlane);
                position = hit.point;
                return hitGround;
            }
            bool hitPlane = battlefield.Raycast(ray, out float distance);
            position = ray.GetPoint(distance);
            return hitPlane;
        }

        private bool IsControlling => battle.Controlled != null && battle.Controlled.Alive &&
            battle.Result == Battle.Outcome.Fighting;

        private void SyncVisuals()
        {
            for (int i = 0; i < battle.Cells.Count; i++)
            {
                Battle.Cell cell = battle.Cells[i];
                Renderer body = bodies[i];
                if (renderedCells[i] != cell)
                {
                    body.gameObject.SetActive(false);
                    Destroy(body.gameObject);
                    bodies[i] = body = MakeCellBody(cell);
                    renderedCells[i] = cell;
                }
                if (body.gameObject.activeSelf != cell.Alive)
                    body.gameObject.SetActive(cell.Alive);
                if (!cell.Alive)
                    continue;

                body.transform.position = GroundWorld(cell.Position, body.transform.localScale.y * 0.5f);
                body.transform.rotation = Quaternion.RotateTowards(body.transform.rotation,
                    Quaternion.LookRotation(World(cell.Facing)), 1100f * Time.deltaTime);
                Color color = CellColor(cell);
                if (cell == battle.Controlled)
                    color = Color.Lerp(color, ControlColor, 0.20f);
                else if (!cell.Defender && cell.TimeInTissue > 0d)
                    color = Color.Lerp(EnemyColor, Color.yellow, 0.35f + (float)cell.TimeInTissue * 0.12f);
                SetColor(body, cell.Flash > 0f ? Color.Lerp(color, Color.white, cell.Flash / 0.13f) : color);
            }

            bool playing = IsControlling;
            bool showHandoff = playing && Time.time < handoffUntil;
            bool slopes = battle.Control != null;
            float footprint = battle.Controlled?.Kind == Battle.CellKind.Macrophage ? Battle.MacrophageScale : 1f;
            marker.gameObject.SetActive(playing && !slopes);
            slopeMarker.enabled = playing && slopes;
            handoffRing.enabled = showHandoff && !slopes;
            slopeHandoff.enabled = showHandoff && slopes;
            reticle.gameObject.SetActive(playing && aimOnGround);
            swingArc.enabled = Time.time < swingUntil;
            if (playing)
            {
                if (slopes)
                    PositionTerrainRing(slopeMarker, battle.Controlled.Position, 1.0f * footprint);
                else
                {
                    marker.position = World(battle.Controlled.Position, 0.09f);
                    marker.localScale = new Vector3(1.8f * footprint, 0.033f, 1.8f * footprint);
                }

                reticle.position = aim + Vector3.up * 0.14f;
            }
            if (showHandoff)
            {
                float age = 1f - (handoffUntil - Time.time) / HandoffDuration;
                float radius = Mathf.Lerp(1.1f, 2.2f, age) * footprint;
                float width = Mathf.Lerp(0.20f, 0.045f, age);
                if (slopes)
                {
                    PositionTerrainRing(slopeHandoff, battle.Controlled.Position, radius);
                    slopeHandoff.widthMultiplier = width;
                }
                else
                {
                    handoffRing.transform.position = World(battle.Controlled.Position, 0.17f);
                    handoffRing.transform.localScale = Vector3.one * radius;
                    handoffRing.widthMultiplier = width;
                }
            }

            float progress = battle.CaptureProgress / Battle.InfectionTime;
            bool taking = mission == Battle.Mission.Take;
            SetColor(site, Color.Lerp(taking ? InfectionColor : ControlColor, taking ? ControlColor : InfectionColor, progress));
            SetColor(siteRim, Color.Lerp(SiteRimColor, taking && !battle.Contested ? ControlColor : InfectionColor,
                battle.Contested ? 0.75f : progress));
            if (battle.Control != null)
            {
                for (int i = 0; i < ControlPointBattle.PointCount; i++)
                {
                    var point = battle.Control.Points[i];
                    Color owner = PointColor(point.Owner);
                    float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 7f);
                    SetColor(pointRims[i], point.Contested ? Color.Lerp(owner, Color.white, pulse) : owner);
                    LineRenderer arc = pointCaptureArcs[i];
                    arc.enabled = !point.Contested && point.Progress > 0f;
                    if (arc.enabled)
                    {
                        SetColor(arc, PointColor(point.Capturing));
                        PositionTerrainRing(arc, point.Position, ControlPointBattle.Radius - 0.18f,
                            Mathf.Clamp01(point.Progress / ControlPointBattle.CaptureTime));
                    }
                    SetColor(pointCenters[i], Color.Lerp(new Color(0.32f, 0.19f, 0.34f), owner, 0.36f));
                }
            }
        }

        private static void PositionTerrainRing(LineRenderer line, Vector2 position, float radius, float fraction = 1f)
        {
            int segments = line.loop ? line.positionCount : line.positionCount - 1;
            for (int i = 0; i < line.positionCount; i++)
            {
                float angle = Mathf.PI * 0.5f - 2f * Mathf.PI * fraction * i / segments;
                Vector2 point = position + radius * new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                line.SetPosition(i, TerrainWorld(point, 0.09f));
            }
        }

        private static Color PointColor(ControlPointBattle.Side side) => side switch
        {
            ControlPointBattle.Side.Allies => NeutrophilColor,
            ControlPointBattle.Side.Invaders => EnemyColor,
            _ => SiteRimColor
        };

        private static Color CellColor(Battle.Cell cell) => cell.Kind switch
        {
            Battle.CellKind.Neutrophil => NeutrophilColor,
            Battle.CellKind.Macrophage => MacrophageColor,
            _ => EnemyColor
        };

        private LineRenderer MakeHandoffRing()
        {
            LineRenderer ring = MakeGroundLine("Control transfer ring");
            ring.loop = true;
            ring.positionCount = 48;
            for (int i = 0; i < ring.positionCount; i++)
            {
                float angle = 2f * Mathf.PI * i / ring.positionCount;
                ring.SetPosition(i, new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f));
            }
            SetColor(ring, ControlColor);
            return ring;
        }

        private void ShapeSwing(Battle.Swing swing)
        {
            if (!swing.Cleaves)
            {
                swingArc.positionCount = battle.Control != null ? 9 : 2;
                for (int i = 0; i < swingArc.positionCount; i++)
                {
                    float distance = Mathf.Lerp(0.43f, Battle.SwingRange, i / (float)(swingArc.positionCount - 1));
                    swingArc.SetPosition(i, new Vector3(0f, distance, 0f));
                }
                return;
            }

            const int arcPoints = 25;
            float halfAngle = swing.HalfAngle * Mathf.Deg2Rad;
            swingArc.positionCount = arcPoints + 2;
            swingArc.SetPosition(0, Vector3.zero);
            for (int i = 0; i < arcPoints; i++)
            {
                float angle = Mathf.Lerp(-halfAngle, halfAngle, i / (float)(arcPoints - 1));
                swingArc.SetPosition(i + 1, new Vector3(Mathf.Sin(angle), Mathf.Cos(angle), 0f) * Battle.SwingRange);
            }
            swingArc.SetPosition(swingArc.positionCount - 1, Vector3.zero);
        }

        private LineRenderer MakeGroundLine(string label)
        {
            var line = new GameObject(label).AddComponent<LineRenderer>();
            line.transform.SetParent(stage, false);
            line.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            line.alignment = LineAlignment.TransformZ;
            line.useWorldSpace = false;
            line.sharedMaterial = material;
            return line;
        }

        private void ShowSwing(Battle.Swing swing)
        {
            swingArc.useWorldSpace = battle.Control != null;
            ShapeSwing(swing);
            if (swingArc.useWorldSpace)
            {
                swingArc.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                Vector2 right = new(swing.Direction.y, -swing.Direction.x);
                for (int i = 0; i < swingArc.positionCount; i++)
                {
                    Vector3 point = swingArc.GetPosition(i);
                    swingArc.SetPosition(i, TerrainWorld(swing.Origin + right * point.x + swing.Direction * point.y, 0.20f));
                }
            }
            else
            {
                swingArc.transform.SetPositionAndRotation(World(swing.Origin, 0.20f),
                    Quaternion.LookRotation(World(swing.Direction)) * Quaternion.Euler(90f, 0f, 0f));
            }
            swingArc.widthMultiplier = swing.Connected ? 0.11f : 0.055f;
            SetColor(swingArc, swing.Connected ? new Color(1f, 0.85f, 0.32f) : new Color(0.61f, 0.76f, 0.83f));
            swingUntil = Time.time + (swing.Connected ? 0.20f : 0.14f);
        }

        private void MakeFace(Transform body)
        {
            Color outer = new(0.82f, 0.97f, 0.86f);
            Color pupil = new(0.045f, 0.035f, 0.095f);
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * 0.18f;
                MakeFaceFeature(body, "Eye", new Vector3(x, 0.22f, 0.41f),
                    new Vector3(0.19f, 0.18f, 0.15f), outer);
                MakeFaceFeature(body, "Pupil", new Vector3(x, 0.23f, 0.477f),
                    new Vector3(0.087f, 0.097f, 0.055f), pupil);
            }
            MakeFaceFeature(body, "Brow ridge", new Vector3(0f, 0.465f, 0.14f),
                new Vector3(0.12f, 0.09f, 0.24f), outer);
        }

        private void MakeFaceFeature(Transform body, string label, Vector3 offset, Vector3 size, Color color)
        {
            Renderer feature = MakeShape(label, PrimitiveType.Sphere, body, body.position, size, color);
            feature.transform.localPosition = offset;
        }

        private Vector2 OffscreenDirection(Vector2 position)
        {
            Vector3 target = GroundWorld(position, 0.2f);
            Vector3 viewport = view.WorldToViewportPoint(target);
            if (viewport.z > 0f)
            {
                if (viewport.x is >= 0f and <= 1f && viewport.y is >= 0f and <= 1f)
                    return Vector2.zero;

                return new Vector2((viewport.x - 0.5f) * view.pixelWidth,
                    (0.5f - viewport.y) * view.pixelHeight).normalized;
            }

            Vector3 offset = target - view.transform.position;
            Vector3 forward = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            return new Vector2(Vector3.Dot(offset, view.transform.right),
                Mathf.Max(0.01f, -Vector3.Dot(offset, forward))).normalized;
        }

        private void ChangeScale(int next)
        {
            scale = next;
            StartMatch();
        }

        private Renderer MakeShape(string label, PrimitiveType shape, Transform parent, Vector3 position,
            Vector3 size, Color color)
        {
            GameObject part = GameObject.CreatePrimitive(shape);
            part.name = label;
            part.transform.SetParent(parent, false);
            part.transform.position = position;
            part.transform.localScale = size;
            Destroy(part.GetComponent<Collider>());
            Renderer renderer = part.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            SetColor(renderer, color);
            return renderer;
        }

        private void SetColor(Renderer renderer, Color color)
        {
            properties.SetColor(BaseColor, color);
            renderer.SetPropertyBlock(properties);
        }

        private void OnDestroy()
        {
            if (material != null)
                Destroy(material);
            if (terrainMaterial != null)
                Destroy(terrainMaterial);
            if (terrainTexture != null)
                Destroy(terrainTexture);
            foreach (Mesh mesh in terrainMeshes)
                Destroy(mesh);
        }

        private static Vector3 World(Vector2 position, float height = 0f) => new(position.x, height, position.y);

        private static Vector3 TerrainWorld(Vector2 position, float height = 0f) =>
            World(position, ControlTerrain.Height(position.x, position.y) + height);

        private Vector3 GroundWorld(Vector2 position, float height = 0f) =>
            battle?.Control != null ? TerrainWorld(position, height) : World(position, height);

        private void DrawCellHealthBars()
        {
            Vector2 center = battle.Controlled?.Position ?? new Vector2(focus.x, focus.z);
            foreach (Battle.Cell cell in battle.Cells)
            {
                if (!cell.Alive || !TryHealthBar(cell, center, out Vector3 viewport, out float visibility))
                    continue;

                SandboxHud.DrawCellHealth(viewport, cell.Health / cell.MaxHealth, cell.Defender,
                    cell == battle.Controlled, visibility);
            }
        }

        private bool TryHealthBar(Battle.Cell cell, Vector2 center, out Vector3 viewport, out float visibility)
        {
            viewport = Vector3.zero;
            visibility = 0f;
            float distanceSquared = (cell.Position - center).sqrMagnitude;
            if (distanceSquared >= HealthBarRange * HealthBarRange)
                return false;

            Vector3 label = GroundWorld(cell.Position, cell.BodySize.y + 0.18f);
            viewport = view.WorldToViewportPoint(label);
            if (viewport.z <= 0f || viewport.x < 0.02f || viewport.x > 0.98f || viewport.y < 0.02f || viewport.y > 0.98f)
                return false;

            Vector3 sight = label - view.transform.position;
            if (battle.Control != null &&
                terrainCollider.Raycast(new Ray(view.transform.position, sight.normalized), out _, sight.magnitude))
                return false;

            visibility = 1f - Mathf.InverseLerp(HealthBarFadeStart, HealthBarRange, Mathf.Sqrt(distanceSquared));
            return true;
        }

        private void OnGUI()
        {
            if (battle != null)
            {
                if (Event.current.type == EventType.Repaint)
                    DrawCellHealthBars();
                if (battle.Control == null && battle.Spectating && battle.Result == Battle.Outcome.Fighting)
                {
                    for (int i = 0; i < battle.Cells.Count; i++)
                    {
                        Battle.Cell cell = battle.Cells[i];
                        string activity = !cell.Alive ? null : cell.Defender ? battle.Defense.Activity(cell) :
                            cell.AssaultTarget?.Alive == true ? mission == Battle.Mission.Take ? "Holding ground" : "Engaging line" : null;
                        if (activity != null)
                            SandboxHud.DrawWorldLabel(activity,
                                view.WorldToViewportPoint(World(cell.Position, cell.BodySize.y + 0.30f)));
                    }
                }
                SandboxHud.Draw(battle, battle.Control == null ? OffscreenDirection(battle.Objective) : Vector2.zero,
                    waitingToStart, Time.time < handoffUntil);
                if (battle.Control != null && battle.Result == Battle.Outcome.Fighting)
                {
                    SandboxHud.DrawWorldLabel("Allied base", view.WorldToViewportPoint(World(ControlPointBattle.BaseFor(true), 0.40f)), NeutrophilColor);
                    SandboxHud.DrawWorldLabel("Invader base", view.WorldToViewportPoint(World(ControlPointBattle.BaseFor(false), 0.40f)), EnemyColor);
                    var left = battle.Control.Points[0];
                    var right = battle.Control.Points[1];
                    Vector2 leftArrow = OffscreenDirection(left.Position);
                    Vector2 rightArrow = OffscreenDirection(right.Position);
                    bool notice = waitingToStart || Time.time < handoffUntil;
                    if (leftArrow != Vector2.zero)
                        SandboxHud.DrawObjectiveMarker(leftArrow, "Open", left.Contested || left.Progress > 0f, notice);
                    if (rightArrow != Vector2.zero)
                        SandboxHud.DrawObjectiveMarker(rightArrow, "Channel", right.Contested || right.Progress > 0f, notice,
                            Vector2.Dot(leftArrow, rightArrow) > 0.94f ? 32f : 0f);
                }
                if (battle.AwaitingHandoff)
                {
                    if (battle.Control != null)
                        SandboxHud.DrawRedeploy(battle, screenPointer);
                    else if (battle.Defenders > 0)
                        SandboxHud.DrawRoster(battle, rosterPage, screenPointer);
                }
            }
        }
    }
}
