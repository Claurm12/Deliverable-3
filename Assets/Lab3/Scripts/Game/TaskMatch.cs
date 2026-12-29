using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Delivery3
{
    public class TaskMatch : NetObject
    {
        public const byte TypeId = 201;

        public override bool InterpolateTransform => false;

        const float MatchSeconds = 420f;
        const float CompleteDisplaySeconds = 1f;
        const float ResultDisplaySeconds = 4f;
        const int Segments = 48;

        const float AlarmMaxVolume = 0.20f;
        const float AlarmFadeExtraRadius = 6f;

        class TaskData
        {
            public TaskType type;
            public Vector3 position;
            public Transform anchor;
            public float radius;
            public float required;
            public float progress;
            public float displayProgress;
            public bool complete;
            public float completedAt;
            public float lastMashTime;
            public Light alarmLight;
            public LineRenderer circle;
        }

        readonly List<TaskData> m_tasks = new List<TaskData>();
        readonly Dictionary<string, int> m_lastPlayerTaskActionId = new Dictionary<string, int>();

        LobbyServer m_server;
        LinkingContext m_linking;
        Shader m_shader;
        bool m_shaderMissing;

        float m_remaining;
        string m_result = "";
        bool m_ready;

        float m_resultShownAt = -1f;
        bool m_returningToLobby;

        int m_activeTaskIndex = -1;

        // --- audio ---
        readonly List<bool> m_audioPrevComplete = new List<bool>();
        readonly List<AudioSource> m_alarmSources = new List<AudioSource>();
        string m_audioPrevResult = "";
        float m_holdSendTimer;
        KeyCode[] m_comboSequence;
        int m_comboStep;

        GameObject m_taskArrow;
        Mesh m_arrowMesh;
        Material m_arrowMaterial;
        bool m_arrowShaderMissing;

        private GUIStyle m_boxStyle;
        private GUIStyle m_textStyle;
        private GUIStyle m_promptCardStyle;
        private GUIStyle m_promptTitleStyle;
        private GUIStyle m_promptSubStyle;
        private GUIStyle m_winCardStyle;
        private GUIStyle m_loseCardStyle;
        private GUIStyle m_endTitleStyle;
        private GUIStyle m_endSubStyle;
        private Texture2D m_shadowTex;
        private Texture2D m_barBgTex;
        private Texture2D m_barFillTex;

        void Start()
        {
            if (LobbyGUI.NeedsSession())
                return;

            if (SceneManager.GetActiveScene().name != LobbySession.GameScene)
            {
                Destroy(gameObject);
                return;
            }

            LobbySession session = LobbySession.Instance;

            if (session.IsHost)
                session.Server.SetupTasks(this);
        }

        public void Setup(LobbyServer server, LinkingContext linking)
        {
            m_server = server;
            m_linking = linking;
            m_remaining = MatchSeconds;
            m_lastPlayerTaskActionId.Clear();

            int chased = 0;

            foreach (LobbyServer.Player player in server.Players)
            {
                if (player.data.playerRole == "Chased")
                    chased++;
            }

            int needed = 5 + 2 * (chased - 1);
            TaskPoint[] points = FindObjectsOfType<TaskPoint>();

            if (chased < 1 || points.Length < needed)
            {
                m_ready = true;

                string problem =
                    "[TASKS] Need " + needed +
                    " task points, found " + points.Length + ".";

                Debug.LogError(problem);

                server.EndMatch(
                    "Not enough task points. Match cancelled.");

                m_result = server.MatchResult;
                return;
            }

            for (int i = points.Length - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                TaskPoint temp = points[i];
                points[i] = points[j];
                points[j] = temp;
            }

            List<TaskPoint> prioritized = new List<TaskPoint>();
            HashSet<TaskType> usedTypes = new HashSet<TaskType>();

            for (int i = 0; i < points.Length; i++)
            {
                if (!usedTypes.Contains(points[i].taskType))
                {
                    usedTypes.Add(points[i].taskType);
                    prioritized.Add(points[i]);
                }
            }

            for (int i = 0; i < points.Length; i++)
            {
                if (!prioritized.Contains(points[i]))
                    prioritized.Add(points[i]);
            }

            points = prioritized.ToArray();

            for (int i = 0; i < needed; i++)
            {
                TaskPoint pt = points[i];
                float req = Mathf.Max(1f, pt.durationOrHits);

                if (pt.taskType == TaskType.KeyCombo)
                    req = 4f;
                else if (pt.taskType == TaskType.TalkToNpc)
                    req = 3.5f;

                Vector3 taskPos = pt.transform.position;

                if (pt.taskType == TaskType.TalkToNpc)
                {
                    Transform chosenSpawn = pt.transform;
                    if (pt.npcSpawnPoints != null && pt.npcSpawnPoints.Length > 0)
                    {
                        List<Transform> validSpawns = new List<Transform>();
                        for (int s = 0; s < pt.npcSpawnPoints.Length; s++)
                        {
                            if (pt.npcSpawnPoints[s] != null)
                                validSpawns.Add(pt.npcSpawnPoints[s]);
                        }
                        if (validSpawns.Count > 0)
                            chosenSpawn = validSpawns[Random.Range(0, validSpawns.Count)];
                    }

                    taskPos = chosenSpawn.position;
                    server.SpawnInformantNpc(chosenSpawn.position, chosenSpawn.eulerAngles.y + 180f);
                }

                TaskData td = new TaskData
                {
                    type = pt.taskType,
                    position = taskPos,
                    anchor = pt.transform,
                    radius = Mathf.Max(0.5f, pt.radius),
                    required = req,
                    alarmLight = pt.alarmLight
                };

                m_tasks.Add(td);
            }

            for (int i = needed; i < points.Length; i++)
            {
                if (points[i].alarmLight != null)
                    points[i].alarmLight.enabled = false;
            }

            m_ready = true;

            Debug.Log(
                "[TASKS] Picked " + needed +
                " spots for " + chased + " chased.");
        }

        void Update()
        {
            UpdateLocalInteraction();
            UpdateDisplayProgress();
            UpdateCircles();
            UpdateAlarmLights();
            UpdateTaskArrow();
            UpdateAudio();

            if (!string.IsNullOrEmpty(m_result) && m_resultShownAt < 0f)
                m_resultShownAt = Time.time;

            if (!m_returningToLobby && m_resultShownAt >= 0f && Time.time - m_resultShownAt >= ResultDisplaySeconds)
            {
                m_returningToLobby = true;
                if (LobbySession.Instance != null && LobbySession.Instance.Client != null)
                    LobbySession.Instance.Client.ResetMatchReplication();

                SceneManager.LoadScene(LobbySession.RoomScene);
            }
        }

        void UpdateDisplayProgress()
        {
            bool isHost = m_server != null;
            Keyboard kb = Keyboard.current;
            bool holdingE = kb != null && kb.eKey.isPressed && !GameUI.IsTypingInChat && Application.isFocused;

            for (int i = 0; i < m_tasks.Count; i++)
            {
                TaskData task = m_tasks[i];

                if (task.complete)
                {
                    task.displayProgress = task.required;
                    continue;
                }

                if (isHost)
                {
                    task.displayProgress = task.progress;
                    continue;
                }

                bool locallyAdvancing =
                    i == m_activeTaskIndex &&
                    ((task.type == TaskType.StandZone) ||
                     ((task.type == TaskType.HoldKey || task.type == TaskType.TalkToNpc) && holdingE));

                if (locallyAdvancing)
                {
                    float maxPredicted = Mathf.Min(task.required * 0.98f, task.progress + 0.6f);
                    if (task.displayProgress < maxPredicted)
                        task.displayProgress = Mathf.Min(maxPredicted, task.displayProgress + Time.deltaTime);
                }

                if (task.progress > task.displayProgress)
                {
                    float catchUpSpeed = Mathf.Max(2.5f, (task.progress - task.displayProgress) * 10f);
                    task.displayProgress = Mathf.MoveTowards(task.displayProgress, task.progress, catchUpSpeed * Time.deltaTime);
                }
                else if (task.progress < task.displayProgress)
                {
                    if (task.type == TaskType.KeyCombo && task.progress <= 0.001f)
                    {
                        task.displayProgress = 0f;
                    }
                    else if (task.type == TaskType.CarAlarmMash)
                    {
                        task.displayProgress = Mathf.MoveTowards(task.displayProgress, task.progress, 2f * Time.deltaTime);
                    }
                }
            }
        }

        void UpdateAlarmLights()
        {
            bool blink = Mathf.Repeat(Time.time * 4f, 1f) < 0.5f;
            for (int i = 0; i < m_tasks.Count; i++)
            {
                if (m_tasks[i].alarmLight != null)
                {
                    m_tasks[i].alarmLight.enabled =
                        m_ready && !m_tasks[i].complete &&
                        (m_tasks[i].type == TaskType.CarAlarmMash || m_tasks[i].type == TaskType.KeyCombo) &&
                        blink;
                }
            }
        }

        int FindInsideTaskIndex(Vector3 playerPosition)
        {
            int bestIndex = -1;
            float bestDist = float.PositiveInfinity;

            for (int i = 0; i < m_tasks.Count; i++)
            {
                TaskData task = m_tasks[i];
                if (task.complete)
                    continue;

                Vector3 delta = task.position - playerPosition;
                if (Mathf.Abs(delta.y) > 1.5f)
                    continue;

                float distSq = delta.x * delta.x + delta.z * delta.z;
                if (distSq <= task.radius * task.radius && distSq < bestDist)
                {
                    bestDist = distSq;
                    bestIndex = i;
                }
            }

            return bestIndex;
        }

        bool TryGetLocalPlayer(out LobbyClient client, out NetPlayer netPlayer)
        {
            client = null;
            netPlayer = null;

            if (LobbyGUI.NeedsSession() || LobbySession.Instance == null)
                return false;

            client = LobbySession.Instance.Client;
            if (client == null)
                return false;

            LinkingContext linking = client.GetComponent<LinkingContext>();
            if (linking == null)
                linking = FindObjectOfType<LinkingContext>();

            GameObject localPlayer = linking != null
                ? linking.Find(NetObject.ComputeId(client.userName))
                : null;

            netPlayer = localPlayer != null ? localPlayer.GetComponent<NetPlayer>() : null;
            return netPlayer != null && !netPlayer.isDead;
        }

        void UpdateLocalInteraction()
        {
            if (!m_ready || !string.IsNullOrEmpty(m_result))
            {
                m_activeTaskIndex = -1;
                return;
            }

            if (!TryGetLocalPlayer(out LobbyClient client, out NetPlayer netPlayer) ||
                !client.Teams.TryGetValue(client.userName, out PlayerDTO2 player) ||
                player.playerRole != "Chased")
            {
                m_activeTaskIndex = -1;
                return;
            }

            int insideIdx = FindInsideTaskIndex(netPlayer.transform.position);

            if (insideIdx != m_activeTaskIndex)
            {
                m_activeTaskIndex = insideIdx;
                m_holdSendTimer = 0f;
                m_comboStep = 0;

                if (insideIdx >= 0 && m_tasks[insideIdx].type == TaskType.KeyCombo)
                    GenerateComboSequence();
            }

            if (m_activeTaskIndex < 0 || GameUI.IsTypingInChat || !Application.isFocused)
                return;

            TaskData currentTask = m_tasks[m_activeTaskIndex];
            if (currentTask.complete)
                return;

            Keyboard kb = Keyboard.current;
            if (kb == null)
                return;

            switch (currentTask.type)
            {
                case TaskType.HoldKey:
                case TaskType.TalkToNpc:
                    if (kb.eKey.isPressed)
                    {
                        m_holdSendTimer += Time.deltaTime;
                        if (m_holdSendTimer >= 0.2f)
                        {
                            PlayTaskSfx(a => a.mashTick, 0.35f, 1f);
                            client.SendTaskAction(m_activeTaskIndex, m_holdSendTimer);
                            m_holdSendTimer = 0f;
                        }
                    }
                    else
                    {
                        if (m_holdSendTimer > 0.02f)
                            client.SendTaskAction(m_activeTaskIndex, m_holdSendTimer);
                        m_holdSendTimer = 0f;
                    }
                    break;

                case TaskType.CarAlarmMash:
                    if (kb.eKey.wasPressedThisFrame)
                    {
                        PlayTaskSfx(a => a.mashTick, 0.9f, Random.Range(0.9f, 1.15f));
                        client.SendTaskAction(m_activeTaskIndex, 1f, reliable: true);
                    }
                    break;

                case TaskType.KeyCombo:
                    if (m_comboSequence != null && m_comboStep < m_comboSequence.Length)
                    {
                        KeyCode expected = m_comboSequence[m_comboStep];
                        if (WasComboKeyPressedThisFrame(kb, expected))
                        {
                            m_comboStep++;
                            PlayTaskSfx(a => a.comboOk, 1f, 1f + 0.12f * m_comboStep);
                            client.SendTaskAction(m_activeTaskIndex, 1f, reliable: true);
                        }
                        else if (AnyOtherComboKeyPressedThisFrame(kb, expected))
                        {
                            m_comboStep = 0;
                            PlayTaskSfx(a => a.comboWrong, 1f, 1f);
                            client.SendTaskAction(m_activeTaskIndex, -999f, reliable: true);
                        }
                    }
                    break;

                case TaskType.StandZone:
                    break;
            }
        }

        void GenerateComboSequence()
        {
            KeyCode[] pool = { KeyCode.Q, KeyCode.E, KeyCode.R, KeyCode.T };
            m_comboSequence = new KeyCode[4];
            for (int i = 0; i < 4; i++)
                m_comboSequence[i] = pool[Random.Range(0, pool.Length)];
            m_comboStep = 0;
        }

        static bool WasComboKeyPressedThisFrame(Keyboard kb, KeyCode key)
        {
            switch (key)
            {
                case KeyCode.Q: return kb.qKey.wasPressedThisFrame;
                case KeyCode.E: return kb.eKey.wasPressedThisFrame;
                case KeyCode.R: return kb.rKey.wasPressedThisFrame;
                case KeyCode.T: return kb.tKey.wasPressedThisFrame;
                default: return false;
            }
        }

        static bool AnyOtherComboKeyPressedThisFrame(Keyboard kb, KeyCode expected)
        {
            KeyCode[] pool = { KeyCode.Q, KeyCode.E, KeyCode.R, KeyCode.T };
            for (int i = 0; i < pool.Length; i++)
            {
                if (pool[i] != expected && WasComboKeyPressedThisFrame(kb, pool[i]))
                    return true;
            }
            return false;
        }

        public void OnPlayerTaskAction(string playerName, int taskIndex, float amount, int actionId = -1)
        {
            if (m_server == null || !m_ready || m_server.MatchEnded)
                return;

            if (actionId >= 0)
            {
                if (m_lastPlayerTaskActionId.TryGetValue(playerName, out int lastId) && actionId <= lastId)
                    return;

                m_lastPlayerTaskActionId[playerName] = actionId;
            }

            if (taskIndex < 0 || taskIndex >= m_tasks.Count)
                return;

            TaskData task = m_tasks[taskIndex];
            if (task.complete || task.type == TaskType.StandZone)
                return;

            LobbyServer.Player srvPlayer = null;
            foreach (LobbyServer.Player p in m_server.Players)
            {
                if (p.name == playerName)
                {
                    srvPlayer = p;
                    break;
                }
            }

            if (srvPlayer == null || srvPlayer.data.playerRole != "Chased")
                return;

            GameObject go = m_linking.Find(NetObject.ComputeId(playerName));
            NetPlayer np = go != null ? go.GetComponent<NetPlayer>() : null;
            if (np == null || np.isDead)
                return;

            Vector3 delta = np.LogicPosition - task.position;
            if (Mathf.Abs(delta.y) > 1.5f)
                return;

            float distSq = delta.x * delta.x + delta.z * delta.z;
            if (distSq > (task.radius + 0.5f) * (task.radius + 0.5f))
                return;

            if (amount <= -900f)
            {
                task.progress = 0f;
                return;
            }

            float clampedDelta = Mathf.Clamp(amount, 0f, 1.5f);
            task.progress = Mathf.Min(task.required, task.progress + clampedDelta);
            task.lastMashTime = Time.time;

            if (task.progress >= task.required)
            {
                task.complete = true;
                task.completedAt = Time.time;
                CheckAllTasksComplete();
            }
        }

        void CheckAllTasksComplete()
        {
            int completed = 0;
            for (int i = 0; i < m_tasks.Count; i++)
            {
                if (m_tasks[i].complete)
                    completed++;
            }

            if (m_tasks.Count > 0 && completed == m_tasks.Count)
            {
                m_server.EndMatch("All tasks done. Chased win!");
                m_result = m_server.MatchResult;
            }
        }

        void UpdateTaskArrow()
        {
            if (!m_ready || !string.IsNullOrEmpty(m_result))
            {
                HideTaskArrow();
                return;
            }

            if (!TryGetLocalPlayer(out LobbyClient client, out NetPlayer netPlayer) ||
                !client.Teams.TryGetValue(client.userName, out PlayerDTO2 player) ||
                player.playerRole != "Chased")
            {
                HideTaskArrow();
                return;
            }

            Vector3 playerPosition = netPlayer.transform.position;
            Vector3 direction = Vector3.zero;
            float nearestDistance = float.PositiveInfinity;
            bool insideTask = false;

            foreach (TaskData task in m_tasks)
            {
                if (task.complete)
                    continue;

                Vector3 delta = task.position - playerPosition;
                float heightDifference = Mathf.Abs(delta.y);
                delta.y = 0f;

                float distance = delta.sqrMagnitude;

                if (heightDifference <= 1.5f &&
                    distance <= task.radius * task.radius)
                {
                    insideTask = true;
                    break;
                }

                if (distance < nearestDistance)
                {
                    nearestDistance = distance;
                    direction = delta;
                }
            }

            if (insideTask || nearestDistance == float.PositiveInfinity ||
                direction.sqrMagnitude < 0.0001f)
            {
                HideTaskArrow();
                return;
            }

            if (m_taskArrow == null)
                CreateTaskArrow();

            if (m_taskArrow == null)
                return;

            m_taskArrow.SetActive(true);
            m_taskArrow.transform.position = playerPosition + Vector3.up * 2.5f;
            m_taskArrow.transform.rotation = Quaternion.LookRotation(direction);
        }

        void HideTaskArrow()
        {
            if (m_taskArrow != null)
                m_taskArrow.SetActive(false);
        }

        void CreateTaskArrow()
        {
            if (m_arrowShaderMissing)
                return;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null)
                shader = Shader.Find("Standard");

            if (shader == null)
            {
                Debug.LogError("[TASKS] Can't find a shader for the arrow!");
                m_arrowShaderMissing = true;
                return;
            }

            m_taskArrow = new GameObject("Local task arrow");
            m_taskArrow.transform.SetParent(transform, false);

            float h = 0.09f;
            Vector2[] outline = new Vector2[]
            {
                new Vector2(-0.10f, -0.35f),
                new Vector2( 0.10f, -0.35f),
                new Vector2( 0.10f,  0.00f),
                new Vector2( 0.28f,  0.00f),
                new Vector2( 0.00f,  0.42f),
                new Vector2(-0.28f,  0.00f),
                new Vector2(-0.10f,  0.00f)
            };

            int n = outline.Length;
            List<Vector3> verts = new List<Vector3>();
            List<int> tris = new List<int>();

            for (int i = 0; i < n; i++)
                verts.Add(new Vector3(outline[i].x, h, outline[i].y));

            tris.AddRange(new int[] { 0, 2, 1, 0, 6, 2, 5, 4, 3 });

            for (int i = 0; i < n; i++)
                verts.Add(new Vector3(outline[i].x, -h, outline[i].y));

            tris.AddRange(new int[]
            {
                n + 0, n + 1, n + 2,
                n + 0, n + 2, n + 6,
                n + 5, n + 3, n + 4
            });

            for (int i = 0; i < n; i++)
            {
                int next = (i + 1) % n;
                int baseIdx = verts.Count;

                Vector3 t0 = new Vector3(outline[i].x, h, outline[i].y);
                Vector3 t1 = new Vector3(outline[next].x, h, outline[next].y);
                Vector3 b0 = new Vector3(outline[i].x, -h, outline[i].y);
                Vector3 b1 = new Vector3(outline[next].x, -h, outline[next].y);

                verts.Add(t0);
                verts.Add(t1);
                verts.Add(b1);
                verts.Add(b0);

                tris.Add(baseIdx + 0);
                tris.Add(baseIdx + 1);
                tris.Add(baseIdx + 2);
                tris.Add(baseIdx + 0);
                tris.Add(baseIdx + 2);
                tris.Add(baseIdx + 3);
            }

            m_arrowMesh = new Mesh();
            m_arrowMesh.vertices = verts.ToArray();
            m_arrowMesh.triangles = tris.ToArray();
            m_arrowMesh.RecalculateNormals();
            m_arrowMesh.RecalculateBounds();

            MeshFilter filter = m_taskArrow.AddComponent<MeshFilter>();
            filter.sharedMesh = m_arrowMesh;

            MeshRenderer arrowRenderer = m_taskArrow.AddComponent<MeshRenderer>();
            arrowRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            arrowRenderer.receiveShadows = false;

            m_arrowMaterial = new Material(shader);
            Color color = new Color(1f, 0.82f, 0.1f, 1f);

            if (m_arrowMaterial.HasProperty("_BaseColor"))
                m_arrowMaterial.SetColor("_BaseColor", color);
            if (m_arrowMaterial.HasProperty("_Color"))
                m_arrowMaterial.SetColor("_Color", color);
            if (m_arrowMaterial.HasProperty("_Cull"))
                m_arrowMaterial.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);

            arrowRenderer.sharedMaterial = m_arrowMaterial;
        }

        public void ServerUpdate()
        {
            if (m_server == null || !m_ready)
                return;

            if (m_server.MatchEnded)
                m_result = m_server.MatchResult;
            else
                UpdateServer();
        }

        void UpdateServer()
        {
            if (m_remaining <= Time.deltaTime)
            {
                m_remaining = 0f;
                m_server.EndMatch("Time's up. Hunter wins!");
                m_result = m_server.MatchResult;
                return;
            }

            m_remaining -= Time.deltaTime;

            for (int i = 0; i < m_tasks.Count; i++)
            {
                TaskData task = m_tasks[i];
                if (task.complete)
                    continue;

                if (task.type == TaskType.StandZone)
                {
                    bool occupied = false;
                    foreach (LobbyServer.Player player in m_server.Players)
                    {
                        if (player.data.playerRole != "Chased")
                            continue;

                        GameObject go = m_linking.Find(NetObject.ComputeId(player.name));
                        NetPlayer np = go != null ? go.GetComponent<NetPlayer>() : null;
                        if (np == null || np.isDead)
                            continue;

                        Vector3 delta = np.LogicPosition - task.position;
                        if (Mathf.Abs(delta.y) <= 1.5f &&
                            (delta.x * delta.x + delta.z * delta.z) <= task.radius * task.radius)
                        {
                            occupied = true;
                            break;
                        }
                    }

                    if (occupied)
                    {
                        task.progress = Mathf.Min(task.required, task.progress + Time.deltaTime);
                        if (task.progress >= task.required)
                        {
                            task.complete = true;
                            task.completedAt = Time.time;
                        }
                    }
                }

                if (task.type == TaskType.CarAlarmMash &&
                    task.progress > 0f &&
                    Time.time - task.lastMashTime > 0.65f)
                {
                    task.progress = Mathf.Max(0f, task.progress - Time.deltaTime * 1.5f);
                }
            }

            CheckAllTasksComplete();
        }

        public override void Write(BinaryWriter writer)
        {
            writer.Write(m_ready);
            writer.Write(m_remaining);
            writer.Write(m_result);
            writer.Write(m_tasks.Count);

            foreach (TaskData task in m_tasks)
            {
                writer.Write((byte)task.type);
                writer.Write(task.position.x);
                writer.Write(task.position.y);
                writer.Write(task.position.z);
                writer.Write(task.radius);
                writer.Write(task.required);
                writer.Write(task.progress);
                writer.Write(task.complete);
            }
        }

        public override void Read(BinaryReader reader)
        {
            bool netReady = reader.ReadBoolean();
            float netRemaining = reader.ReadSingle();
            string netResult = reader.ReadString();
            int count = reader.ReadInt32();

            if (count < 0 || count > 31)
                throw new InvalidDataException("Bad task count: " + count);

            bool isHostInstance = m_server != null;

            if (!isHostInstance)
            {
                m_ready = netReady;
                m_remaining = netRemaining;
                m_result = netResult;
            }

            while (m_tasks.Count < count)
                m_tasks.Add(new TaskData());

            while (m_tasks.Count > count)
            {
                int last = m_tasks.Count - 1;

                if (m_tasks[last].circle != null)
                {
                    Destroy(m_tasks[last].circle.sharedMaterial);
                    Destroy(m_tasks[last].circle.gameObject);
                }

                m_tasks.RemoveAt(last);
            }

            for (int i = 0; i < count; i++)
            {
                TaskType netType = (TaskType)reader.ReadByte();
                Vector3 netPos = new Vector3(
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle());
                float netRadius = reader.ReadSingle();
                float netRequired = reader.ReadSingle();
                float netProgress = reader.ReadSingle();
                bool netComplete = reader.ReadBoolean();

                if (isHostInstance)
                    continue;

                TaskData task = m_tasks[i];
                task.type = netType;
                task.position = netPos;
                task.radius = netRadius;
                task.required = netRequired;
                task.progress = netProgress;

                if (netComplete && !task.complete)
                {
                    task.completedAt = Time.time;
                    task.displayProgress = task.required;
                }

                task.complete = netComplete;
            }
        }

        void UpdateCircles()
        {
            LobbyClient client = LobbySession.Instance.Client;
            PlayerDTO2 player;

            bool show =
                client != null &&
                client.Teams.TryGetValue(client.userName, out player) &&
                player.playerRole == "Chased";

            foreach (TaskData task in m_tasks)
            {
                bool visible =
                    show &&
                    m_ready &&
                    (!task.complete ||
                     Time.time - task.completedAt < CompleteDisplaySeconds);

                if (!visible)
                {
                    if (task.circle != null)
                        task.circle.gameObject.SetActive(false);

                    continue;
                }

                if (task.circle == null)
                    task.circle = CreateCircle();

                if (task.circle == null)
                    continue;

                task.circle.gameObject.SetActive(true);

                task.circle.transform.position =
                    task.position + Vector3.up * 0.06f;

                for (int i = 0; i < Segments; i++)
                {
                    float angle = 2f * Mathf.PI * i / Segments;

                    Vector3 point = new Vector3(
                        Mathf.Cos(angle),
                        0f,
                        Mathf.Sin(angle));

                    task.circle.SetPosition(i, point * task.radius);
                }

                Color baseColor = task.type == TaskType.TalkToNpc
                    ? new Color(0.2f, 0.85f, 1f)
                    : (task.type == TaskType.KeyCombo ? new Color(0.85f, 0.3f, 1f) : Color.red);

                float shown = task.complete ? task.required : task.displayProgress;

                Color color = task.complete
                    ? Color.green
                    : Color.Lerp(
                        baseColor,
                        Color.green,
                        Mathf.Clamp01(shown / Mathf.Max(0.01f, task.required)));

                Material material = task.circle.sharedMaterial;

                if (material.HasProperty("_BaseColor"))
                    material.SetColor("_BaseColor", color);

                if (material.HasProperty("_Color"))
                    material.SetColor("_Color", color);
            }
        }

        LineRenderer CreateCircle()
        {
            if (m_shader == null && !m_shaderMissing)
            {
                m_shader = Shader.Find("Universal Render Pipeline/Unlit");

                if (m_shader == null)
                    m_shader = Shader.Find("Sprites/Default");

                if (m_shader == null)
                {
                    Debug.LogError(
                        "[TASKS] Can't find a shader for the circles!");

                    m_shaderMissing = true;
                }
            }

            if (m_shader == null)
                return null;

            GameObject go = new GameObject("Task circle");
            go.transform.SetParent(transform, false);

            LineRenderer line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = false;
            line.loop = true;
            line.positionCount = Segments;
            line.startWidth = 0.15f;
            line.endWidth = 0.15f;
            line.sharedMaterial = new Material(m_shader);

            return line;
        }

        private Texture2D MakeGradTex(int w, int h, Color top, Color bottom, Color border, int borderSize)
        {
            Texture2D tex = new Texture2D(w, h);
            Color[] pixels = new Color[w * h];

            for (int y = 0; y < h; y++)
            {
                float t = (float)y / (h - 1);
                Color rowColor = Color.Lerp(bottom, top, t);

                for (int x = 0; x < w; x++)
                {
                    bool isBorder = x < borderSize || x >= w - borderSize || y < borderSize || y >= h - borderSize;
                    pixels[y * w + x] = isBorder ? border : rowColor;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return tex;
        }

        private void InitStyles()
        {
            if (m_boxStyle != null) return;

            Color gold = new Color(1.00f, 0.82f, 0.20f, 1f);
            Color winBorder = new Color(0.44f, 0.86f, 0.24f, 1f);
            Color loseBorder = new Color(1.00f, 0.45f, 0.18f, 1f);

            m_shadowTex = new Texture2D(2, 2);
            Color sc = new Color(0.05f, 0.04f, 0.08f, 0.55f);
            m_shadowTex.SetPixels(new[] { sc, sc, sc, sc });
            m_shadowTex.Apply();

            m_barBgTex = new Texture2D(2, 2);
            Color bgc = new Color(0.08f, 0.09f, 0.12f, 1f);
            m_barBgTex.SetPixels(new[] { bgc, bgc, bgc, bgc });
            m_barBgTex.Apply();

            m_barFillTex = new Texture2D(2, 2);
            Color fgc = new Color(0.36f, 0.86f, 0.28f, 1f);
            m_barFillTex.SetPixels(new[] { fgc, fgc, fgc, fgc });
            m_barFillTex.Apply();

            m_boxStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = MakeGradTex(64, 64,
                    new Color(0.22f, 0.23f, 0.28f, 0.94f),
                    new Color(0.14f, 0.15f, 0.19f, 0.96f), gold, 3) },
                padding = new RectOffset(14, 14, 10, 10)
            };

            m_textStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 16,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                richText = true,
                wordWrap = true,
                normal = { textColor = Color.white }
            };

            m_promptCardStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = MakeGradTex(64, 64,
                    new Color(0.18f, 0.22f, 0.28f, 0.95f),
                    new Color(0.11f, 0.13f, 0.17f, 0.97f), gold, 3) },
                padding = new RectOffset(18, 18, 12, 12)
            };

            m_promptTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 17,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                richText = true,
                normal = { textColor = gold }
            };

            m_promptSubStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                richText = true,
                normal = { textColor = Color.white }
            };

            m_winCardStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = MakeGradTex(64, 64,
                    new Color(0.16f, 0.28f, 0.20f, 0.96f),
                    new Color(0.11f, 0.17f, 0.14f, 0.98f), winBorder, 3) },
                padding = new RectOffset(28, 28, 22, 22)
            };

            m_loseCardStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = MakeGradTex(64, 64,
                    new Color(0.28f, 0.16f, 0.16f, 0.96f),
                    new Color(0.16f, 0.11f, 0.13f, 0.98f), loseBorder, 3) },
                padding = new RectOffset(28, 28, 22, 22)
            };

            m_endTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 32,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                richText = true,
                normal = { textColor = gold }
            };

            m_endSubStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                richText = true,
                normal = { textColor = new Color(0.95f, 0.96f, 0.92f) }
            };
        }

        void OnGUI()
        {
            if (!m_ready)
                return;

            InitStyles();

            int completed = 0;

            foreach (TaskData task in m_tasks)
            {
                if (task.complete)
                    completed++;
            }

            int seconds = Mathf.CeilToInt(Mathf.Max(0f, m_remaining));

            string text =
                "<color=#FFD166>Tasks:</color> <color=#70FF5C>" + completed + "/" + m_tasks.Count + "</color>" +
                "\n<color=#FFD166>Time:</color> " + (seconds / 60).ToString("00") + ":" + (seconds % 60).ToString("00");

            float boxW = 260f;
            float boxH = 74f;
            Rect boxRect = new Rect(Screen.width - boxW - 16f, 14f, boxW, boxH);

            GUI.DrawTexture(new Rect(boxRect.x + 6f, boxRect.y + 8f, boxRect.width, boxRect.height), m_shadowTex);
            GUI.Box(boxRect, "", m_boxStyle);
            GUI.Label(boxRect, text, m_textStyle);

            if (string.IsNullOrEmpty(m_result) && m_activeTaskIndex >= 0 && m_activeTaskIndex < m_tasks.Count)
            {
                TaskData active = m_tasks[m_activeTaskIndex];
                if (!active.complete)
                {
                    float pw = 420f;
                    float ph = 104f;
                    Rect pRect = new Rect((Screen.width - pw) * 0.5f, Screen.height - ph - 34f, pw, ph);

                    GUI.DrawTexture(new Rect(pRect.x + 6f, pRect.y + 8f, pRect.width, pRect.height), m_shadowTex);
                    GUILayout.BeginArea(pRect, m_promptCardStyle);

                    string title = "";
                    string subtitle = "";

                    switch (active.type)
                    {
                        case TaskType.HoldKey:
                            title = "GAS PUMP SABOTAGE";
                            subtitle = "Hold <color=#70FF5C>[E]</color> to fill tank";
                            break;
                        case TaskType.CarAlarmMash:
                            title = "<color=#FF6B35>CAR ALARM TRIGGERED!</color>";
                            subtitle = "Mash <color=#FFD166>[E]</color> rapidly to cut the siren!";
                            break;
                        case TaskType.KeyCombo:
                            title = "STREETLIGHT HACK";
                            subtitle = FormatComboPrompt();
                            break;
                        case TaskType.TalkToNpc:
                            title = "<color=#5CE1E6>INFORMANT</color>";
                            subtitle = "Stay close & hold <color=#70FF5C>[E]</color> to talk";
                            break;
                        case TaskType.StandZone:
                            title = "SIGNAL CAPTURE";
                            subtitle = "Stay inside the zone until it turns green";
                            break;
                    }

                    GUILayout.Label(title, m_promptTitleStyle);
                    GUILayout.Label(subtitle, m_promptSubStyle);
                    GUILayout.Space(6);

                    float shown = active.complete ? active.required : active.displayProgress;
                    float pct = Mathf.Clamp01(shown / Mathf.Max(0.01f, active.required));
                    Rect barRect = GUILayoutUtility.GetRect(pw - 40f, 16f);
                    GUI.DrawTexture(barRect, m_barBgTex);
                    GUI.DrawTexture(new Rect(barRect.x, barRect.y, barRect.width * pct, barRect.height), m_barFillTex);

                    GUILayout.EndArea();
                }
            }

            if (!string.IsNullOrEmpty(m_result))
            {
                string role = "Chased";
                LobbyClient client = LobbySession.Instance.Client;

                if (client != null && !string.IsNullOrEmpty(client.userName) &&
                    client.Teams.TryGetValue(client.userName, out PlayerDTO2 dto) &&
                    !string.IsNullOrEmpty(dto.playerRole))
                {
                    role = dto.playerRole;
                }

                bool hunterWins = m_result.Contains("Hunter wins");
                bool chasedWins = m_result.Contains("Chased win");
                bool hasWinner = hunterWins || chasedWins;

                bool won = (hunterWins && role == "Hunter") ||
                           (chasedWins && role == "Chased");

                string headline = hasWinner
                    ? (won ? "<color=#70FF5C>YOU WIN</color>" : "<color=#FF6B35>YOU LOSE</color>")
                    : "<color=#FFD166>MATCH ENDED</color>";

                float leftSec = Mathf.Max(0f, ResultDisplaySeconds - (m_resultShownAt >= 0f ? Time.time - m_resultShownAt : 0f));

                float endW = 460f;
                float endH = 156f;
                Rect endRect = new Rect((Screen.width - endW) * 0.5f, (Screen.height - endH) * 0.5f, endW, endH);

                GUIStyle cardStyle = !hasWinner
                    ? m_boxStyle
                    : (won ? m_winCardStyle : m_loseCardStyle);

                GUI.DrawTexture(new Rect(endRect.x + 8f, endRect.y + 10f, endRect.width, endRect.height), m_shadowTex);
                GUILayout.BeginArea(endRect, cardStyle);
                GUILayout.Label(headline, m_endTitleStyle);
                GUILayout.Space(4);
                GUILayout.Label(m_result, m_endSubStyle);
                GUILayout.Space(6);
                GUILayout.Label("<color=#FFD166>Returning to lobby in " + Mathf.CeilToInt(leftSec) + "s...</color>", m_endSubStyle);
                GUILayout.EndArea();
            }
        }

        string FormatComboPrompt()
        {
            if (m_comboSequence == null || m_comboSequence.Length == 0)
                return "";

            string result = "Press sequence: ";
            for (int i = 0; i < m_comboSequence.Length; i++)
            {
                string keyName = m_comboSequence[i].ToString();
                if (i < m_comboStep)
                    result += "<color=#70FF5C>[" + keyName + "]</color> ";
                else if (i == m_comboStep)
                    result += "<color=#FFD166><b>[" + keyName + "]</b></color> ";
                else
                    result += "[" + keyName + "] ";
            }
            return result;
        }

        static void PlayTaskSfx(System.Func<AudioManager, AudioClip> pick, float volume, float pitch)
        {
            AudioManager am = AudioManager.Instance;
            if (am != null)
                am.Play2D(pick(am), volume, pitch);
        }

        float ComputeAlarmProximityVolume(TaskData task, bool hasLocalPlayer, Vector3 playerPos, bool isChased)
        {
            if (!hasLocalPlayer || !isChased)
                return 0f;

            Vector3 delta = task.position - playerPos;
            delta.y = 0f;
            float dist = delta.magnitude;

            float outerRadius = task.radius + AlarmFadeExtraRadius;
            if (dist >= outerRadius)
                return 0f;
            if (dist <= task.radius)
                return AlarmMaxVolume;

            float t = 1f - Mathf.InverseLerp(task.radius, outerRadius, dist);
            return AlarmMaxVolume * t;
        }

        void UpdateAudio()
        {
            AudioManager am = AudioManager.Instance;
            if (am == null)
                return;

            bool matchOver = !string.IsNullOrEmpty(m_result);
            bool hasLocalPlayer = TryGetLocalPlayer(out LobbyClient localClient, out NetPlayer localPlayer);
            bool isChased = hasLocalPlayer &&
                            localClient.Teams.TryGetValue(localClient.userName, out PlayerDTO2 localDto) &&
                            localDto.playerRole == "Chased";
            Vector3 playerPos = hasLocalPlayer ? localPlayer.transform.position : Vector3.zero;
            float sfxScale = am.sfxVolume * am.masterVolume;

            for (int i = 0; i < m_tasks.Count; i++)
            {
                TaskData task = m_tasks[i];

                if (m_audioPrevComplete.Count <= i)
                    m_audioPrevComplete.Add(task.complete);
                else if (task.complete && !m_audioPrevComplete[i])
                    am.Play2D(am.taskComplete, 0.8f);
                m_audioPrevComplete[i] = task.complete;

                while (m_alarmSources.Count <= i)
                    m_alarmSources.Add(null);

                bool alarmActive = m_ready && !matchOver && !task.complete &&
                                   task.type == TaskType.CarAlarmMash;
                float proxVol = alarmActive
                    ? ComputeAlarmProximityVolume(task, hasLocalPlayer, playerPos, isChased)
                    : 0f;

                AudioSource alarm = m_alarmSources[i];
                if (alarmActive && alarm == null)
                {
                    alarm = am.CreateLoop(
                        am.carAlarmLoop,
                        task.position,
                        transform,
                        volume: 0f,
                        spatialBlend: 0f);
                    m_alarmSources[i] = alarm;
                }

                if (alarm != null)
                {
                    if (!alarmActive)
                    {
                        if (alarm.isPlaying) alarm.Stop();
                        Destroy(alarm.gameObject);
                        m_alarmSources[i] = null;
                    }
                    else
                    {
                        alarm.spatialBlend = 0f;
                        alarm.volume = Mathf.Clamp01(proxVol * sfxScale);

                        if (alarm.volume > 0.001f)
                        {
                            if (!alarm.isPlaying) alarm.Play();
                        }
                        else if (alarm.isPlaying)
                        {
                            alarm.Pause();
                        }
                    }
                }
            }

            if (matchOver && m_result != m_audioPrevResult)
            {
                string role = "Chased";
                LobbyClient client = LobbySession.Instance != null ? LobbySession.Instance.Client : null;
                if (client != null && !string.IsNullOrEmpty(client.userName) &&
                    client.Teams.TryGetValue(client.userName, out PlayerDTO2 dto) &&
                    !string.IsNullOrEmpty(dto.playerRole))
                {
                    role = dto.playerRole;
                }

                bool hunterWins = m_result.Contains("Hunter wins");
                bool chasedWins = m_result.Contains("Chased win");
                bool won = (hunterWins && role == "Hunter") || (chasedWins && role == "Chased");

                am.DuckMusic(0.25f, ResultDisplaySeconds);
                if (hunterWins || chasedWins)
                    am.Play2D(won ? am.win : am.lose, 1f);
                else
                    am.Play2D(am.taskComplete, 1f);
            }
            m_audioPrevResult = m_result;
        }

        void OnDestroy()
        {
            foreach (AudioSource alarm in m_alarmSources)
            {
                if (alarm != null)
                    Destroy(alarm.gameObject);
            }

            if (m_arrowMesh != null)
                Destroy(m_arrowMesh);

            if (m_arrowMaterial != null)
                Destroy(m_arrowMaterial);

            foreach (TaskData task in m_tasks)
            {
                if (task.circle != null &&
                    task.circle.sharedMaterial != null)
                {
                    Destroy(task.circle.sharedMaterial);
                }
            }
        }
    }
}