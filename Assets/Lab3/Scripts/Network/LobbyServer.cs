using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using UnityEngine;
using UnityEngine.AI;

namespace Delivery3
{
    public abstract class LobbyServer : MonoBehaviour
    {
        public string serverName = "MyRoom";
        public int port = 9050;
        public int maxPlayers = 4;

        [Header("0 = Hunter | 1..N = Chased Prefabs | Last = Informant")]
        public GameObject[] networkPrefabs;

        public string LocalHostIP { get; private set; } = "127.0.0.1";

        public class Player
        {
            public object connection;
            public PlayerDTO2 data;
            public int pingMs = -1;
            public float lastSeen;
            public float nextShotTime;
            public float verticalVelocity;
            public int assignedPrefabType = 1;

            public string name
            {
                get { return data.playerName; }
            }
        }

        protected struct NetEvent
        {
            public object from;
            public byte[] data;
        }

        protected readonly ConcurrentQueue<NetEvent> m_inbox =
            new ConcurrentQueue<NetEvent>();

        readonly List<Player> m_players = new List<Player>();

        public IList<Player> Players
        {
            get { return m_players.AsReadOnly(); }
        }

        public bool Started { get; private set; }
        public bool MatchEnded { get; private set; }
        public string MatchResult { get; private set; } = "";
        public abstract bool IsRunning { get; }

        protected ReplicationManagerServer m_replicationServer;
        protected LinkingContext m_linkingContext;

        NpcCrowd m_npcCrowd;
        TaskMatch m_taskMatch;
        readonly List<int> m_informantIds = new List<int>();

        private float m_tickTimer;
        private const float ServerTickRate = 0.05f;
        private const float RewindHitRadius = 0.85f;

        readonly Dictionary<int, SnapshotBuffer> m_positionHistory =
            new Dictionary<int, SnapshotBuffer>();

        class ServerBullet
        {
            public int id;
            public string owner;
            public Vector3 velocity;
            public float dieAt;
        }

        readonly List<ServerBullet> m_bullets = new List<ServerBullet>();

        public static string GetLocalHostIP()
        {
            try
            {
                using (Socket socket = new Socket(
                    AddressFamily.InterNetwork,
                    SocketType.Dgram,
                    ProtocolType.Udp))
                {
                    socket.Connect("8.8.8.8", 65530);
                    IPEndPoint endPoint = socket.LocalEndPoint as IPEndPoint;
                    if (endPoint != null && !IPAddress.IsLoopback(endPoint.Address))
                        return endPoint.Address.ToString();
                }
            }
            catch { }

            try
            {
                string hostName = Dns.GetHostName();
                IPHostEntry hostEntry = Dns.GetHostEntry(hostName);
                foreach (IPAddress ip in hostEntry.AddressList)
                {
                    if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                        return ip.ToString();
                }
            }
            catch { }

            return "127.0.0.1";
        }

        public virtual bool StartServer()
        {
            LocalHostIP = GetLocalHostIP();
            Log("[SERVER] Local IP: " + LocalHostIP + ":" + port);

            Transform serverCtxTransform = transform.Find("ServerLinkingContext");
            GameObject serverCtxGo = serverCtxTransform != null
                ? serverCtxTransform.gameObject
                : new GameObject("ServerLinkingContext");
            serverCtxGo.transform.SetParent(transform, false);

            m_linkingContext = serverCtxGo.GetComponent<LinkingContext>();
            if (m_linkingContext == null)
                m_linkingContext = serverCtxGo.AddComponent<LinkingContext>();

            m_replicationServer = new ReplicationManagerServer(m_linkingContext);
            return true;
        }

        public abstract void StopServer();
        protected abstract void Send(object connection, byte[] message);
        protected abstract void Drop(object connection);

        protected virtual string Describe(object connection)
        {
            return connection.ToString();
        }

        protected void SendText(object connection, string text)
        {
            Send(connection, Messages.Text(text));
        }

        protected virtual void Update()
        {
            NetEvent e;

            while (m_inbox.TryDequeue(out e))
            {
                if (e.data == null)
                {
                    OnConnectionLost(e.from);
                    continue;
                }

                string text;
                PlayerDTO2 dto;
                int objectId;
                Vector3 pos;
                float rotY;
                Vector3 dir;
                PlayerInput[] inputs;
                float shotTick;
                MsgType type;

                try
                {
                    type = Messages.Read(
                        e.data,
                        out text,
                        out dto,
                        out objectId,
                        out pos,
                        out rotY,
                        out dir,
                        out inputs,
                        out shotTick);
                }
                catch (Exception ex)
                {
                    Log("[SERVER] Invalid message discarded from " + Describe(e.from) + ": " + ex.Message);
                    continue;
                }

                Player player = Find(e.from);
                if (player != null)
                    player.lastSeen = Time.realtimeSinceStartup;

                if (type == MsgType.Player)
                    OnPlayerData(e.from, player, dto);
                else if (type == MsgType.Input)
                    OnInputs(e.from, player, objectId, inputs);
                else if (type == MsgType.Shoot)
                    OnShoot(e.from, player, objectId, pos, dir, shotTick);
                else
                    OnText(e.from, player, text);
            }

            if (Started)
            {
                if (m_taskMatch != null)
                    m_taskMatch.ServerUpdate();

                if (!MatchEnded)
                    UpdateBullets();

                m_tickTimer += Time.deltaTime;
                if (m_tickTimer >= ServerTickRate)
                {
                    m_tickTimer -= ServerTickRate;
                    if (m_tickTimer >= ServerTickRate)
                        m_tickTimer = 0f;
                    ServerTick();
                }
            }
        }

        protected virtual void ServerTick()
        {
            if (!Started || m_replicationServer == null)
                return;

            int tick = m_replicationServer.CurrentSequence;

            foreach (Player p in m_players)
            {
                int netId = NetObject.ComputeId(p.name);
                GameObject go = m_linkingContext.Find(netId);
                if (go != null)
                {
                    NetObject netObj = go.GetComponent<NetObject>();
                    Vector3 currentPos = netObj != null ? netObj.LogicPosition : go.transform.position;
                    float currentYaw = netObj != null ? netObj.AuthoritativeYaw : go.transform.eulerAngles.y;

                    RecordPositionHistory(netId, tick, currentPos, currentYaw);
                    m_replicationServer.MarkUpdate(netId);
                }
            }

            foreach (ServerBullet b in m_bullets)
                m_replicationServer.MarkUpdate(b.id);

            if (m_npcCrowd != null)
            {
                foreach (NetPlayer npc in m_npcCrowd.Players)
                {
                    RecordPositionHistory(npc.id, tick, npc.LogicPosition, npc.AuthoritativeYaw);
                    m_replicationServer.MarkUpdate(npc.id);
                }
            }

            for (int i = 0; i < m_informantIds.Count; i++)
                m_replicationServer.MarkUpdate(m_informantIds[i]);

            if (m_taskMatch != null)
                m_replicationServer.MarkUpdate(m_taskMatch.id);

            byte[] replicationPacket = m_replicationServer.WritePacket();
            if (replicationPacket != null && replicationPacket.Length > 0)
                BroadcastCustomBytes(replicationPacket);
        }

        void RecordPositionHistory(int netId, int tick, Vector3 pos, float yaw)
        {
            if (!m_positionHistory.TryGetValue(netId, out SnapshotBuffer buffer))
            {
                buffer = new SnapshotBuffer(20);
                m_positionHistory[netId] = buffer;
            }
            buffer.Add(tick, pos, yaw);
        }

        void OnText(object from, Player player, string text)
        {
            int colon = text.IndexOf(':');
            string type = colon < 0 ? text : text.Substring(0, colon);
            string content = colon < 0 ? "" : text.Substring(colon + 1);

            switch (type)
            {
                case "CHAT":
                    if (player == null) break;
                    Log("[CHAT] " + player.name + ": " + content);
                    Broadcast("CHAT:" + player.name + ": " + content);
                    break;

                case "PING":
                    if (player == null) break;
                    string[] parts = content.Split(',');
                    SendText(from, "PONG:" + parts[0]);
                    int ping;
                    if (parts.Length > 1 && int.TryParse(parts[1], out ping))
                        player.pingMs = ping;
                    break;

                case "LEAVE":
                    if (player != null)
                        RemovePlayer(player, "left");
                    Drop(from);
                    break;

                case "TASK":
                    if (player == null || !Started || MatchEnded || m_taskMatch == null) break;
                    string[] tParts = content.Split(',');
                    if (tParts.Length >= 2 &&
                        int.TryParse(tParts[0], out int taskIdx) &&
                        float.TryParse(tParts[1], System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out float amount))
                    {
                        int actionId = -1;
                        if (tParts.Length >= 3)
                            int.TryParse(tParts[2], out actionId);

                        m_taskMatch.OnPlayerTaskAction(player.name, taskIdx, amount, actionId);
                    }
                    break;
            }
        }

        void OnPlayerData(object from, Player player, PlayerDTO2 dto)
        {
            string name = (dto.playerName ?? "").Replace(",", "").Replace(":", "").Trim();
            if (name.Length == 0)
                name = "Player";

            dto.playerName = name;

            if (player != null)
            {
                if (dto.playerName != player.name)
                {
                    SendRoomStateTo(from);
                    return;
                }

                if (Started)
                    dto.playerRole = player.data.playerRole;

                player.data = dto;
                SendRoomState();
                return;
            }

            if (Started && !MatchEnded)
            {
                Refuse(from, "The game has already started");
                return;
            }

            if (m_players.Count >= maxPlayers)
            {
                Refuse(from, "The room is full (" + maxPlayers + "/" + maxPlayers + ")");
                return;
            }

            if (FindByName(name) != null)
            {
                Refuse(from, "The name " + name + " is already taken");
                return;
            }

            Player newPlayer = new Player
            {
                connection = from,
                data = dto,
                lastSeen = Time.realtimeSinceStartup,
                assignedPrefabType = 0
            };

            m_players.Add(newPlayer);

            int netId = NetObject.ComputeId(name);
            EnsureServerObject(netId, 0);

            if (m_replicationServer != null)
                m_replicationServer.MarkCreate(netId);

            BroadcastSystem(name + " joined");
            SendRoomState();
        }

        int GetRandomChasedPrefabType()
        {
            if (networkPrefabs == null || networkPrefabs.Length <= 1)
                return 0;

            int informantIdx = GameManager.Instance != null
                ? GameManager.Instance.informantPrefabIndex
                : networkPrefabs.Length - 1;

            List<int> validChasedIndices = new List<int>();
            for (int i = 1; i < networkPrefabs.Length; i++)
            {
                if (i == informantIdx || networkPrefabs[i] == null)
                    continue;

                if (networkPrefabs[i].GetComponent<InformantNpc>() != null)
                    continue;

                validChasedIndices.Add(i);
            }

            if (validChasedIndices.Count == 0)
                return 1 < networkPrefabs.Length ? 1 : 0;

            return validChasedIndices[UnityEngine.Random.Range(0, validChasedIndices.Count)];
        }

        static void HideServerVisuals(GameObject go)
        {
            if (go == null)
                return;

            Renderer[] renderers = go.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
                renderers[i].enabled = false;
        }

        GameObject EnsureServerObject(int id, int prefabType)
        {
            if (networkPrefabs == null || networkPrefabs.Length == 0)
                return null;

            int validType =
                prefabType >= 0 &&
                prefabType < networkPrefabs.Length &&
                networkPrefabs[prefabType] != null
                    ? prefabType
                    : 0;

            if (networkPrefabs[validType] == null)
                return null;

            GameObject go = m_linkingContext.Find(id);
            Vector3 oldPos = Vector3.zero;
            Quaternion oldRot = Quaternion.identity;

            if (go != null)
            {
                NetObject existing = go.GetComponent<NetObject>();
                if (existing != null && existing.type == validType)
                    return go;

                oldPos = go.transform.position;
                oldRot = go.transform.rotation;
                Destroy(go);
                m_linkingContext.Unregister(id);
            }

            go = Instantiate(networkPrefabs[validType], oldPos, oldRot);
            go.name = "ServerPlayer_" + id + "_Type" + validType;
            DontDestroyOnLoad(go);

            NetObject n = go.GetComponent<NetObject>();
            if (n == null)
                n = go.AddComponent<NetPlayer>();

            n.id = id;
            n.type = (byte)validType;

            PlayerController ctrl = go.GetComponent<PlayerController>();
            if (ctrl != null)
                ctrl.enabled = false;

            Rigidbody body = go.GetComponent<Rigidbody>();
            if (body != null)
                body.isKinematic = true;

            Animator animator = go.GetComponentInChildren<Animator>();
            if (animator != null)
                animator.applyRootMotion = false;

            HideServerVisuals(go);

            m_linkingContext.Register(go, id);
            return go;
        }

        public int SpawnInformantNpc(Vector3 position, float yaw)
        {
            if (m_linkingContext == null)
                return -1;

            int informantIdx = GameManager.Instance != null
                ? GameManager.Instance.informantPrefabIndex
                : (networkPrefabs != null ? networkPrefabs.Length - 1 : 0);

            GameObject go = null;
            if (networkPrefabs != null &&
                informantIdx >= 0 &&
                informantIdx < networkPrefabs.Length &&
                networkPrefabs[informantIdx] != null)
            {
                go = Instantiate(networkPrefabs[informantIdx], position, Quaternion.Euler(0f, yaw, 0f));
            }
            else if (GameManager.Instance != null)
            {
                go = GameManager.Instance.InstantiateInformantPrefab(out byte fallbackType);
                informantIdx = fallbackType;
                go.transform.position = position;
                go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            }
            else
            {
                go = new GameObject("ServerInformant");
                go.transform.position = position;
                go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            }

            go.name = "ServerInformant_" + m_informantIds.Count;
            DontDestroyOnLoad(go);

            NetObject netObj = go.GetComponent<NetObject>();
            if (netObj == null)
                netObj = go.AddComponent<InformantNpc>();

            int netId = m_linkingContext.Register(go);
            netObj.id = netId;
            netObj.type = (byte)Mathf.Max(0, informantIdx);
            netObj.AuthoritativePosition = position;
            netObj.AuthoritativeYaw = yaw;
            netObj.HasAuthoritativeState = true;

            HideServerVisuals(go);
            m_informantIds.Add(netId);

            if (m_replicationServer != null)
            {
                m_replicationServer.MarkCreate(netId);
                m_replicationServer.MarkUpdate(netId);
            }

            return netId;
        }

        void DestroyInformants()
        {
            for (int i = 0; i < m_informantIds.Count; i++)
            {
                int id = m_informantIds[i];
                if (m_linkingContext != null)
                {
                    GameObject go = m_linkingContext.Find(id);
                    if (go != null)
                        Destroy(go);
                    m_linkingContext.Unregister(id);
                }
            }
            m_informantIds.Clear();

            InformantNpc[] leftovers = FindObjectsOfType<InformantNpc>();
            for (int i = 0; i < leftovers.Length; i++)
                Destroy(leftovers[i].gameObject);
        }

        public void ApplyInputFromHost(int objectId, PlayerInput input)
        {
            foreach (Player p in m_players)
            {
                if (NetObject.ComputeId(p.name) == objectId)
                {
                    SimulatePlayerInput(p, objectId, input, true);
                    return;
                }
            }
        }

        void OnInputs(object from, Player player, int objectId, PlayerInput[] inputs)
        {
            if (player == null || MatchEnded || inputs == null || objectId != NetObject.ComputeId(player.name))
                return;

            for (int i = 0; i < inputs.Length; i++)
            {
                SimulatePlayerInput(player, objectId, inputs[i], false);
            }
        }

        void SimulatePlayerInput(Player player, int objectId, PlayerInput input, bool isLocalHostPlayer)
        {
            if (MatchEnded)
                return;

            int prefabType = player.data.playerRole == "Hunter" ? 0 : player.assignedPrefabType;
            GameObject go = EnsureServerObject(objectId, prefabType);
            if (go == null)
                return;

            NetPlayer np = go.GetComponent<NetPlayer>();
            if (np != null && input.number <= np.lastInput)
                return;

            if (np != null && np.isDead)
                return;

            NetObject netObj = go.GetComponent<NetObject>();
            MovementState state = new MovementState
            {
                position = netObj != null ? netObj.LogicPosition : go.transform.position,
                yaw = netObj != null ? netObj.AuthoritativeYaw : go.transform.eulerAngles.y,
                verticalVelocity = player.verticalVelocity
            };

            MovementState next = Movement.Step(state, input);
            player.verticalVelocity = next.verticalVelocity;

            if (netObj != null)
            {
                netObj.AuthoritativePosition = next.position;
                netObj.AuthoritativeYaw = next.yaw;
                netObj.HasAuthoritativeState = true;
            }

            go.transform.position = next.position;
            go.transform.rotation = Quaternion.Euler(0f, next.yaw, 0f);

            if (np != null)
            {
                np.lastInput = input.number;
                np.verticalVelocity = next.verticalVelocity;
                np.isMoving = new Vector2(input.x, input.z).sqrMagnitude > 0.01f;
                np.ApplyAnimationState();
            }

            if (m_replicationServer != null)
                m_replicationServer.MarkUpdate(objectId);
        }

        public void SpawnNpcs(NpcCrowd crowd)
        {
            if (!Started || m_npcCrowd != null || crowd == null)
                return;

            m_npcCrowd = crowd;
            crowd.Spawn(this, m_linkingContext, networkPrefabs, m_replicationServer);

            Vector3 hunterPos = Vector3.zero;
            List<Vector3> usedSpawns = new List<Vector3>();

            foreach (Player p in m_players)
            {
                if (p.data.playerRole == "Hunter")
                {
                    GameObject hGo = m_linkingContext.Find(NetObject.ComputeId(p.name));
                    if (hGo != null)
                    {
                        hunterPos = hGo.transform.position;
                        usedSpawns.Add(hunterPos);
                    }
                    break;
                }
            }

            foreach (Player p in m_players)
            {
                if (p.data.playerRole != "Chased")
                    continue;

                int netId = NetObject.ComputeId(p.name);
                GameObject go = m_linkingContext.Find(netId);
                if (go == null)
                    continue;

                Vector3 randomPos = GetRandomChasedSpawnOnMap(
                    crowd.transform.position,
                    crowd.spawnRadius,
                    hunterPos,
                    usedSpawns);
                usedSpawns.Add(randomPos);

                float randomYaw = UnityEngine.Random.Range(0f, 360f);
                go.transform.position = randomPos;
                go.transform.rotation = Quaternion.Euler(0f, randomYaw, 0f);

                NetObject netObj = go.GetComponent<NetObject>();
                if (netObj != null)
                {
                    netObj.AuthoritativePosition = randomPos;
                    netObj.AuthoritativeYaw = randomYaw;
                    netObj.HasAuthoritativeState = true;
                }

                int tick = m_replicationServer != null ? m_replicationServer.CurrentSequence : 0;
                RecordPositionHistory(netId, tick, randomPos, randomYaw);

                if (m_replicationServer != null)
                    m_replicationServer.MarkUpdate(netId);
            }

            int npcTick = m_replicationServer != null ? m_replicationServer.CurrentSequence : 0;
            foreach (NetPlayer npc in crowd.Players)
            {
                if (npc != null)
                {
                    HideServerVisuals(npc.gameObject);
                    RecordPositionHistory(npc.id, npcTick, npc.LogicPosition, npc.AuthoritativeYaw);
                }
            }
        }

        Vector3 GetRandomChasedSpawnOnMap(Vector3 mapCenter, float mapRadius, Vector3 hunterPos, List<Vector3> usedSpawns)
        {
            float minDistFromHunter = Mathf.Min(18f, mapRadius * 0.6f);
            const float MinDistBetweenPlayers = 3f;
            const float ClearanceRadius = 0.85f;

            for (int attempt = 0; attempt < 60; attempt++)
            {
                Vector2 offset = UnityEngine.Random.insideUnitCircle * mapRadius;
                Vector3 candidate = new Vector3(
                    mapCenter.x + offset.x,
                    0f,
                    mapCenter.z + offset.y);

                if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 2f, NavMesh.AllAreas))
                    continue;

                Vector3 flatHit = new Vector3(hit.position.x, 0f, hit.position.z);
                Vector3 flatHunter = new Vector3(hunterPos.x, 0f, hunterPos.z);

                if (Vector3.Distance(flatHit, flatHunter) < minDistFromHunter)
                    continue;

                bool tooClose = false;
                for (int j = 0; j < usedSpawns.Count; j++)
                {
                    Vector3 other = new Vector3(usedSpawns[j].x, 0f, usedSpawns[j].z);
                    if (Vector3.Distance(flatHit, other) < MinDistBetweenPlayers)
                    {
                        tooClose = true;
                        break;
                    }
                }
                if (tooClose)
                    continue;

                Vector3 checkCenter = hit.position + Vector3.up * 1.0f;
                Collider[] overlaps = Physics.OverlapSphere(
                    checkCenter,
                    ClearanceRadius,
                    Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore);

                bool blockedByBuilding = false;
                for (int c = 0; c < overlaps.Length; c++)
                {
                    Collider col = overlaps[c];
                    if (col == null)
                        continue;

                    if (col.bounds.size.y < 0.3f && col.bounds.max.y <= hit.position.y + 0.1f)
                        continue;

                    blockedByBuilding = true;
                    break;
                }

                if (!blockedByBuilding)
                    return new Vector3(hit.position.x, Movement.GroundY, hit.position.z);
            }

            if (NavMesh.SamplePosition(mapCenter, out NavMeshHit centerHit, 5f, NavMesh.AllAreas))
                return new Vector3(centerHit.position.x, Movement.GroundY, centerHit.position.z);

            return new Vector3(mapCenter.x, Movement.GroundY, mapCenter.z);
        }
        public void SetupTasks(TaskMatch tasks)
        {
            if (!Started || m_taskMatch != null || tasks == null)
                return;

            m_taskMatch = tasks;
            tasks.id = m_linkingContext.Register(tasks.gameObject);
            tasks.type = TaskMatch.TypeId;

            m_replicationServer.MarkCreate(tasks.id);
            tasks.Setup(this, m_linkingContext);
        }

        public void EndMatch(string result)
        {
            if (!Started || MatchEnded)
                return;

            MatchResult = result;
            MatchEnded = true;

            Broadcast("CHAT:* " + result);
            Log("[GAME] " + result);
        }

        void OnShoot(object from, Player player, int objectId, Vector3 pos, Vector3 dir, float shotTick = -1f)
        {
            if (player == null || MatchEnded)
                return;

            TrySpawnBullet(player, objectId, pos, dir, shotTick);
        }

        public void ShootFromHost(int objectId, Vector3 pos, Vector3 dir, float shotTick = -1f)
        {
            if (MatchEnded)
                return;

            foreach (Player p in m_players)
            {
                if (NetObject.ComputeId(p.name) == objectId)
                {
                    TrySpawnBullet(p, objectId, pos, dir, shotTick);
                    return;
                }
            }
        }

        bool TrySpawnBullet(Player player, int objectId, Vector3 pos, Vector3 dir, float shotTick = -1f)
        {
            if (!Started || MatchEnded || m_replicationServer == null)
                return false;

            if (objectId != NetObject.ComputeId(player.name))
                return false;

            if (player.data.playerRole != "Hunter")
                return false;

            GameObject shooter = m_linkingContext.Find(objectId);
            NetPlayer shooterNetPlayer = shooter != null ? shooter.GetComponent<NetPlayer>() : null;

            if (shooterNetPlayer != null && shooterNetPlayer.isDead)
                return false;

            float now = Time.time;
            if (now < player.nextShotTime)
                return false;

            int alive = 0;
            foreach (ServerBullet b in m_bullets)
            {
                if (b.owner == player.name)
                    alive++;
            }

            if (alive >= NetBullet.MaxAlivePerPlayer)
                return false;

            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f)
                return false;

            dir.Normalize();

            if (shooter != null && shooterNetPlayer != null)
            {
                Vector3 authOrigin = shooterNetPlayer.LogicPosition + Vector3.up * 0.5f + dir * 0.8f;
                if (Vector3.Distance(pos, authOrigin) > 4.5f)
                    pos = authOrigin;
            }

            player.nextShotTime = now + NetBullet.Cooldown * 0.8f;

            ResolveRewoundShot(player.name, pos, dir, shotTick);

            NetBullet bullet = NetBullet.CreateVisual(
                pos,
                Quaternion.LookRotation(dir).eulerAngles.y,
                false);

            HideServerVisuals(bullet.gameObject);

            int id = m_linkingContext.Register(bullet.gameObject);
            bullet.id = id;
            bullet.replicaLinking = m_linkingContext;
            bullet.AuthoritativePosition = pos;
            bullet.AuthoritativeYaw = Quaternion.LookRotation(dir).eulerAngles.y;
            bullet.HasAuthoritativeState = true;

            m_bullets.Add(new ServerBullet
            {
                id = id,
                owner = player.name,
                velocity = dir * NetBullet.Speed,
                dieAt = now + NetBullet.Lifetime
            });

            m_replicationServer.MarkCreate(id);

            if (shooterNetPlayer != null)
            {
                shooterNetPlayer.shotCount++;
                shooterNetPlayer.ApplyAnimationState();
                m_replicationServer.MarkUpdate(objectId);
            }

            return true;
        }

        void ResolveRewoundShot(string shooterName, Vector3 origin, Vector3 direction, float shotTick)
        {
            float effectiveTick = shotTick >= 0f ? shotTick : m_replicationServer.CurrentSequence;
            float maxRange = NetBullet.Speed * NetBullet.Lifetime;

            NetPlayer closestTarget = null;
            bool hitNpc = false;
            float closestAlong = float.PositiveInfinity;

            foreach (Player targetPlayer in m_players)
            {
                if (targetPlayer.name == shooterName || targetPlayer.data.playerRole != "Chased")
                    continue;

                int targetId = NetObject.ComputeId(targetPlayer.name);
                GameObject targetGo = m_linkingContext.Find(targetId);
                if (targetGo == null)
                    continue;

                NetPlayer targetNetPlayer = targetGo.GetComponent<NetPlayer>();
                if (targetNetPlayer == null || targetNetPlayer.isDead)
                    continue;

                Vector3 rewoundPos = m_positionHistory.TryGetValue(targetId, out SnapshotBuffer history)
                    ? history.At(effectiveTick)
                    : targetNetPlayer.LogicPosition;

                Vector3 targetCenter = new Vector3(rewoundPos.x, origin.y, rewoundPos.z);
                float distToRay = LagCompensation.DistanceToRay(targetCenter, origin, direction);

                if (distToRay < RewindHitRadius)
                {
                    float along = Vector3.Dot(targetCenter - origin, direction);
                    if (along >= 0f && along <= maxRange && along < closestAlong)
                    {
                        closestAlong = along;
                        closestTarget = targetNetPlayer;
                        hitNpc = false;
                    }
                }
            }

            if (m_npcCrowd != null)
            {
                foreach (NetPlayer npc in m_npcCrowd.Players)
                {
                    Vector3 rewoundPos = m_positionHistory.TryGetValue(npc.id, out SnapshotBuffer history)
                        ? history.At(effectiveTick)
                        : npc.LogicPosition;

                    Vector3 targetCenter = new Vector3(rewoundPos.x, origin.y, rewoundPos.z);
                    float distToRay = LagCompensation.DistanceToRay(targetCenter, origin, direction);

                    if (distToRay < RewindHitRadius)
                    {
                        float along = Vector3.Dot(targetCenter - origin, direction);
                        if (along >= 0f && along <= maxRange && along < closestAlong)
                        {
                            closestAlong = along;
                            closestTarget = npc;
                            hitNpc = true;
                        }
                    }
                }
            }

            if (closestTarget != null)
            {
                if (hitNpc)
                {
                    int npcId = closestTarget.id;
                    if (m_npcCrowd.RemoveNpc(closestTarget))
                    {
                        m_positionHistory.Remove(npcId);
                        OnHunterHitNpc(shooterName);
                    }
                }
                else
                {
                    closestTarget.health = Mathf.Max(0, closestTarget.health - 1);

                    if (closestTarget.health <= 0)
                        SetPlayerDead(closestTarget.id, true);
                    else if (m_replicationServer != null)
                        m_replicationServer.MarkUpdate(closestTarget.id);
                }
            }
        }

        public void OnHunterHitNpc(string hunterName)
        {
            if (!Started || MatchEnded)
                return;

            Player hunterPlayer = FindByName(hunterName);
            if (hunterPlayer == null || hunterPlayer.data.playerRole != "Hunter")
                return;

            int hunterId = NetObject.ComputeId(hunterPlayer.name);
            GameObject go = m_linkingContext.Find(hunterId);
            if (go == null)
                return;

            NetPlayer np = go.GetComponent<NetPlayer>();
            if (np == null || np.isDead)
                return;

            np.health = Mathf.Max(0, np.health - 1);

            if (np.health <= 0)
                SetPlayerDead(hunterId, true);
            else if (m_replicationServer != null)
                m_replicationServer.MarkUpdate(hunterId);
        }

        public void SetPlayerDead(int netId, bool dead)
        {
            GameObject go = m_linkingContext.Find(netId);
            if (go == null)
                return;

            NetPlayer np = go.GetComponent<NetPlayer>();
            if (np != null && np.isDead != dead)
            {
                np.isDead = dead;
                if (dead)
                    np.isMoving = false;

                np.ApplyAnimationState();

                if (m_replicationServer != null)
                    m_replicationServer.MarkUpdate(netId);

                CheckWinLoseCondition();
            }
        }

        void CheckWinLoseCondition()
        {
            if (!Started || MatchEnded)
                return;

            int aliveChased = 0;
            bool anyHunterAlive = false;

            foreach (Player p in m_players)
            {
                int netId = NetObject.ComputeId(p.name);
                GameObject go = m_linkingContext.Find(netId);
                NetPlayer np = go != null ? go.GetComponent<NetPlayer>() : null;
                bool isDead = np != null && np.isDead;

                if (p.data.playerRole == "Hunter")
                {
                    if (!isDead)
                        anyHunterAlive = true;
                }
                else if (p.data.playerRole == "Chased")
                {
                    if (!isDead)
                        aliveChased++;
                }
            }

            if (!anyHunterAlive)
                EndMatch("Hunter is out. Chased win!");
            else if (aliveChased == 0)
                EndMatch("All chased are out. Hunter wins!");
        }

        void UpdateBullets()
        {
            float now = Time.time;
            float dt = Time.deltaTime;

            for (int i = m_bullets.Count - 1; i >= 0; i--)
            {
                ServerBullet b = m_bullets[i];

                if (now >= b.dieAt)
                {
                    DestroyBullet(b.id);
                    m_bullets.RemoveAt(i);
                    continue;
                }

                GameObject bulletGo = m_linkingContext.Find(b.id);
                if (bulletGo == null)
                {
                    m_bullets.RemoveAt(i);
                    continue;
                }

                NetBullet bulletNet = bulletGo.GetComponent<NetBullet>();
                Vector3 previousPos = bulletNet != null ? bulletNet.LogicPosition : bulletGo.transform.position;
                Vector3 bulletPos = previousPos + b.velocity * dt;

                bulletGo.transform.position = bulletPos;

                if (bulletNet != null)
                {
                    bulletNet.AuthoritativePosition = bulletPos;
                    bulletNet.HasAuthoritativeState = true;
                }
            }
        }

        void DestroyBullet(int id)
        {
            GameObject go = m_linkingContext.Find(id);
            if (go != null)
                Destroy(go);

            m_linkingContext.Unregister(id);

            if (m_replicationServer != null)
                m_replicationServer.MarkDestroy(id);
        }

        void Refuse(object to, string reason)
        {
            Log("[SERVER] Refused " + Describe(to) + ": " + reason);
            SendText(to, "ERROR:" + reason);
            Drop(to);
        }

        void OnConnectionLost(object connection)
        {
            Player player = Find(connection);
            if (player != null)
                RemovePlayer(player, "disconnected");
        }

        protected void RemovePlayer(Player player, string reason)
        {
            if (!m_players.Remove(player))
                return;

            int netId = NetObject.ComputeId(player.name);
            GameObject go = m_linkingContext.Find(netId);

            if (go != null)
            {
                Destroy(go);
                m_linkingContext.Unregister(netId);
            }

            m_positionHistory.Remove(netId);

            if (m_replicationServer != null)
                m_replicationServer.MarkDestroy(netId);

            Log("[SERVER] " + player.name + " " + reason);
            BroadcastSystem(player.name + " " + reason);
            SendRoomState();

            if (Started && !MatchEnded)
                CheckWinLoseCondition();
        }

        public void Kick(Player player)
        {
            object connection = player.connection;
            SendText(connection, "KICKED:");
            RemovePlayer(player, "was kicked");
            Drop(connection);
        }

        public void StartGame()
        {
            if (m_players.Count < 2)
            {
                Broadcast("CHAT:* We need at least two players to start!");
                return;
            }

            ResetMatchState();

            int hunterIndex = UnityEngine.Random.Range(0, m_players.Count);

            for (int i = 0; i < m_players.Count; i++)
            {
                Player p = m_players[i];
                bool isHunter = i == hunterIndex;
                p.data.playerRole = isHunter ? "Hunter" : "Chased";
                p.nextShotTime = 0f;
                p.verticalVelocity = 0f;

                int prefabType = isHunter ? 0 : GetRandomChasedPrefabType();
                p.assignedPrefabType = prefabType;

                int netId = NetObject.ComputeId(p.name);
                GameObject go = EnsureServerObject(netId, prefabType);

                if (go != null)
                {
                    go.transform.position = new Vector3(UnityEngine.Random.Range(-3f, 3f), 0.5f, 0f);
                    go.transform.rotation = Quaternion.identity;

                    NetObject netObjComp = go.GetComponent<NetObject>();
                    if (netObjComp != null)
                    {
                        netObjComp.AuthoritativePosition = go.transform.position;
                        netObjComp.AuthoritativeYaw = 0f;
                        netObjComp.HasAuthoritativeState = true;
                    }

                    NetPlayer netPlayerComp = go.GetComponent<NetPlayer>();
                    if (netPlayerComp != null)
                    {
                        netPlayerComp.playerRole = p.data.playerRole;
                        netPlayerComp.health = isHunter ? 3 : 1;
                        netPlayerComp.isDead = false;
                        netPlayerComp.isMoving = false;
                        netPlayerComp.shotCount = 0;
                        netPlayerComp.lastInput = -1;
                        netPlayerComp.verticalVelocity = 0f;
                        netPlayerComp.ApplyAnimationState();
                    }

                    RecordPositionHistory(netId, 0, go.transform.position, 0f);

                    if (m_replicationServer != null)
                    {
                        m_replicationServer.MarkCreate(netId);
                        m_replicationServer.MarkUpdate(netId);
                    }
                }

                SendText(
                    p.connection,
                    isHunter ? "CHAT:You are the HUNTER" : "CHAT:Escape the hunter");
            }

            SendRoomState();

            Started = true;
            Broadcast("START:");
        }

        void SendRoomState()
        {
            Log("[SERVER] Players (" + m_players.Count + "/" + maxPlayers + "): " + Names(", "));
            foreach (Player p in m_players.ToArray())
                SendRoomStateTo(p.connection);
        }

        void SendRoomStateTo(object connection)
        {
            foreach (Player p in m_players.ToArray())
                Send(connection, Messages.Player(p.data));

            SendText(connection, "PLAYERS:" + Names(","));
            SendText(connection, "ROOM:" + serverName + "   " + m_players.Count + "/" + maxPlayers + " players");
        }

        void BroadcastSystem(string text)
        {
            Broadcast("CHAT:* " + text);
        }

        void ResetMatchState()
        {
            DestroyInformants();

            if (m_linkingContext != null)
                m_linkingContext.Clear();

            m_replicationServer = m_linkingContext != null
                ? new ReplicationManagerServer(m_linkingContext)
                : null;

            m_bullets.Clear();
            m_positionHistory.Clear();
            m_npcCrowd = null;
            m_taskMatch = null;
            m_tickTimer = 0f;
            MatchResult = "";
            MatchEnded = false;
            Started = false;
        }

        protected void Broadcast(string text)
        {
            byte[] message = Messages.Text(text);
            foreach (Player p in m_players.ToArray())
                Send(p.connection, message);
        }

        string Names(string separator)
        {
            List<string> names = new List<string>();
            foreach (Player p in m_players)
                names.Add(p.name);
            return string.Join(separator, names);
        }

        protected Player Find(object connection)
        {
            foreach (Player p in m_players)
            {
                if (p.connection.Equals(connection))
                    return p;
            }
            return null;
        }

        Player FindByName(string name)
        {
            foreach (Player p in m_players)
            {
                if (p.name == name)
                    return p;
            }
            return null;
        }

        protected void ClearPlayers()
        {
            foreach (ServerBullet b in m_bullets)
                DestroyBullet(b.id);

            DestroyInformants();

            m_bullets.Clear();
            m_positionHistory.Clear();
            m_players.Clear();
            m_npcCrowd = null;
            m_taskMatch = null;
            MatchResult = "";
            Started = false;
            MatchEnded = false;

            if (m_linkingContext != null)
                m_linkingContext.Clear();
        }

        protected void Log(string message)
        {
            LobbySession.Log(message);
        }

        public virtual void BroadcastCustomBytes(byte[] payload)
        {
            foreach (Player p in m_players)
                Send(p.connection, payload);
        }
    }
}