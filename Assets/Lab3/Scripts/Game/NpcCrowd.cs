using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace Delivery3
{
    public class NpcCrowd : MonoBehaviour
    {
        [Min(1)] public int count = 25;
        [Min(1f)] public float spawnRadius = 35f;
        [Min(1f)] public float wanderRadius = 10f;
        [Min(0.1f)] public float speed = 6f;
        public float modelHeightOffset = 0.5f;
        [Min(0.1f)] public float minJumpDelay = 8f;
        [Min(0.1f)] public float maxJumpDelay = 20f;

        const float JumpForce = 8f;
        const float Gravity = -20f;

        class Npc
        {
            public NetPlayer player;
            public Vector3 groundPosition;
            public Vector3[] corners;
            public int corner;
            public float stateUntil;
            public float turnAt;
            public float pace;
            public float currentSpeed;
            public float nextJumpAt;
            public float jumpHeight;
            public float verticalVelocity;
            public bool jumping;
        }

        readonly List<Npc> m_npcs = new List<Npc>();
        NavMeshPath m_sharedPath;

        LobbyServer m_server;
        LinkingContext m_linking;
        ReplicationManagerServer m_replication;
        bool m_frozen;

        void Awake()
        {
            m_sharedPath = new NavMeshPath();
        }

        public void Spawn(
            LobbyServer server,
            LinkingContext linking,
            GameObject[] prefabs,
            ReplicationManagerServer replication)
        {
            m_server = server;
            m_linking = linking;
            m_replication = replication;

            if (prefabs == null || prefabs.Length < 2)
            {
                Debug.LogError(
                    "[NPC] Hey, add a chased prefab at index 1 or higher!");
                return;
            }

            int informantIdx = GameManager.Instance != null
                ? GameManager.Instance.informantPrefabIndex
                : -1;

            List<int> types = new List<int>();

            for (int i = 1; i < prefabs.Length && i < NetBullet.TypeId; i++)
            {
                if (i != informantIdx &&
                    prefabs[i] != null &&
                    prefabs[i].GetComponent<NetPlayer>() != null &&
                    prefabs[i].GetComponent<InformantNpc>() == null)
                {
                    types.Add(i);
                }
            }

            if (types.Count == 0)
            {
                Debug.LogError(
                    "[NPC] Couldn't find a chased prefab with NetPlayer.");
                return;
            }

            for (int i = 0; i < count; i++)
            {
                Vector3 position;

                if (!TrySample(transform.position, spawnRadius, out position))
                {
                    Debug.LogError(
                        "[NPC] Couldn't find a spawn spot. " +
                        "Check the NavMesh and crowd radius!");
                    break;
                }

                int type = types[Random.Range(0, types.Count)];
                Vector3 spawnPos = position + Vector3.up * modelHeightOffset;
                float spawnYaw = Random.Range(0f, 360f);

                GameObject go = Instantiate(
                    prefabs[type],
                    spawnPos,
                    Quaternion.Euler(0f, spawnYaw, 0f));

                go.name = "NPC";

                PlayerController controller =
                    go.GetComponent<PlayerController>();

                if (controller != null)
                    controller.enabled = false;

                Rigidbody body = go.GetComponent<Rigidbody>();

                if (body != null)
                    body.isKinematic = true;

                Animator animator = go.GetComponentInChildren<Animator>();

                if (animator != null)
                    animator.applyRootMotion = false;

                NetPlayer player = go.GetComponent<NetPlayer>();
                player.type = (byte)type;
                player.id = linking.Register(go);
                player.playerRole = "Chased";
                player.isMoving = false;
                player.AuthoritativePosition = spawnPos;
                player.AuthoritativeYaw = spawnYaw;
                player.HasAuthoritativeState = true;
                player.ApplyAnimationState();

                m_npcs.Add(new Npc
                {
                    player = player,
                    groundPosition = position,
                    stateUntil = Time.time + 0.25f + (i * 0.12f),
                    nextJumpAt = Time.time + JumpDelay()
                });

                replication.MarkCreate(player.id);
            }

            Debug.Log(
                "[NPC] Spawned " + m_npcs.Count + " out of " + count + ".");
        }

        public IEnumerable<NetPlayer> Players
        {
            get
            {
                foreach (Npc npc in m_npcs)
                {
                    if (npc.player != null)
                        yield return npc.player;
                }
            }
        }

        public bool RemoveNpc(NetPlayer player)
        {
            for (int i = 0; i < m_npcs.Count; i++)
            {
                if (m_npcs[i].player != player)
                    continue;

                m_npcs.RemoveAt(i);
                m_linking.Unregister(player.id);
                m_replication.MarkDestroy(player.id);
                Destroy(player.gameObject);
                return true;
            }

            return false;
        }

        void Update()
        {
            if (m_server == null || !m_server.Started)
                return;

            if (m_server.MatchEnded)
            {
                if (!m_frozen)
                {
                    foreach (Npc npc in m_npcs)
                    {
                        if (npc.player == null)
                            continue;

                        npc.jumpHeight = 0f;
                        npc.verticalVelocity = 0f;
                        npc.jumping = false;
                        npc.player.isMoving = false;

                        Vector3 frozenPos =
                            npc.groundPosition +
                            Vector3.up * modelHeightOffset;

                        npc.player.transform.position = frozenPos;
                        npc.player.AuthoritativePosition = frozenPos;
                        npc.player.AuthoritativeYaw = npc.player.transform.eulerAngles.y;
                        npc.player.HasAuthoritativeState = true;

                        npc.player.ApplyAnimationState();
                    }

                    m_frozen = true;
                }

                return;
            }

            foreach (Npc npc in m_npcs)
            {
                if (npc.player == null)
                    continue;

                UpdateWalking(npc);
                UpdateJump(npc);

                Vector3 finalPos =
                    npc.groundPosition +
                    Vector3.up * (modelHeightOffset + npc.jumpHeight);
                float finalYaw = npc.player.transform.eulerAngles.y;

                npc.player.transform.position = finalPos;
                npc.player.AuthoritativePosition = finalPos;
                npc.player.AuthoritativeYaw = finalYaw;
                npc.player.HasAuthoritativeState = true;
            }
        }

        void UpdateWalking(Npc npc)
        {
            if (Time.time >= npc.stateUntil)
            {
                if (npc.player.isMoving)
                {
                    SetMoving(npc, false);
                    npc.stateUntil = Time.time + Random.Range(0.8f, 4f);
                }
                else if (ChoosePath(npc))
                {
                    npc.stateUntil = Time.time +
                        (Random.value < 0.5f
                            ? Random.Range(4f, 9f)
                            : Random.Range(12f, 30f));

                    npc.turnAt = Time.time + Random.Range(2f, 7f);
                    npc.pace = speed * Random.Range(0.8f, 1f);
                    SetMoving(npc, true);
                }
                else
                {
                    npc.stateUntil = Time.time + Random.Range(0.8f, 3f);
                }
            }

            if (!npc.player.isMoving)
            {
                npc.currentSpeed = 0f;
                return;
            }

            if (npc.corners == null || npc.corners.Length == 0)
            {
                if (!ChoosePath(npc))
                {
                    SetMoving(npc, false);
                    npc.stateUntil = Time.time + Random.Range(0.8f, 3f);
                    npc.currentSpeed = 0f;
                    return;
                }
                npc.turnAt = Time.time + Random.Range(2f, 7f);
            }

            if (npc.corner < 0 || npc.corner >= npc.corners.Length)
            {
                npc.corner = Mathf.Clamp(npc.corner, 0, npc.corners.Length - 1);
                if (npc.corner >= npc.corners.Length - 1 && !ChoosePath(npc))
                {
                    SetMoving(npc, false);
                    npc.stateUntil = Time.time + Random.Range(0.8f, 3f);
                    npc.currentSpeed = 0f;
                    return;
                }
            }

            if (Time.time >= npc.turnAt)
            {
                ChoosePath(npc);
                npc.turnAt = Time.time + Random.Range(2f, 7f);
            }

            if (npc.corners == null || npc.corners.Length == 0)
            {
                SetMoving(npc, false);
                npc.currentSpeed = 0f;
                return;
            }

            npc.corner = Mathf.Clamp(npc.corner, 0, npc.corners.Length - 1);
            Vector3 destination = npc.corners[npc.corner];
            Vector3 delta = destination - npc.groundPosition;
            Vector3 flat = new Vector3(delta.x, 0f, delta.z);

            if (flat.sqrMagnitude > 0.001f)
            {
                npc.player.transform.rotation = Quaternion.RotateTowards(
                    npc.player.transform.rotation,
                    Quaternion.LookRotation(flat),
                    360f * Time.deltaTime);
            }

            npc.currentSpeed = Mathf.MoveTowards(
                npc.currentSpeed,
                npc.pace,
                12f * Time.deltaTime);

            npc.groundPosition = Vector3.MoveTowards(
                npc.groundPosition,
                destination,
                npc.currentSpeed * Time.deltaTime);

            if ((npc.groundPosition - destination).sqrMagnitude < 0.01f)
            {
                npc.corner++;

                if (npc.corner >= npc.corners.Length)
                {
                    if (ChoosePath(npc))
                    {
                        npc.turnAt = Time.time + Random.Range(2f, 7f);
                    }
                    else
                    {
                        SetMoving(npc, false);
                        npc.stateUntil = Time.time + Random.Range(0.8f, 3f);
                    }
                }
            }
        }

        void UpdateJump(Npc npc)
        {
            if (!npc.jumping && Time.time >= npc.nextJumpAt)
            {
                npc.verticalVelocity = JumpForce;
                npc.jumping = true;
            }

            if (!npc.jumping)
                return;

            npc.verticalVelocity += Gravity * Time.deltaTime;
            npc.jumpHeight += npc.verticalVelocity * Time.deltaTime;

            if (npc.jumpHeight <= 0f)
            {
                npc.jumpHeight = 0f;
                npc.verticalVelocity = 0f;
                npc.jumping = false;
                npc.nextJumpAt = Time.time + JumpDelay();
            }
        }

        float JumpDelay()
        {
            float min = Mathf.Max(0.1f, minJumpDelay);
            return Random.Range(min, Mathf.Max(min, maxJumpDelay));
        }

        bool ChoosePath(Npc npc)
        {
            if (m_sharedPath == null)
                m_sharedPath = new NavMeshPath();

            float radius = Mathf.Max(wanderRadius, spawnRadius * 0.65f);

            for (int i = 0; i < 4; i++)
            {
                Vector3 destination;

                if (!TrySample(npc.groundPosition, radius, out destination))
                    continue;

                Vector3 offset = destination - transform.position;
                offset.y = 0f;

                if (offset.sqrMagnitude > spawnRadius * spawnRadius)
                    continue;

                Vector3 travel = destination - npc.groundPosition;
                travel.y = 0f;

                if (travel.sqrMagnitude < 9f)
                    continue;

                if (!NavMesh.CalculatePath(
                        npc.groundPosition,
                        destination,
                        NavMesh.AllAreas,
                        m_sharedPath) ||
                    m_sharedPath.status != NavMeshPathStatus.PathComplete ||
                    m_sharedPath.corners.Length < 2)
                {
                    continue;
                }

                npc.corners = m_sharedPath.corners;
                npc.corner = 1;
                return true;
            }

            return false;
        }

        static bool TrySample(
            Vector3 center,
            float radius,
            out Vector3 position)
        {
            for (int attempt = 0; attempt < 12; attempt++)
            {
                Vector2 offset = Random.insideUnitCircle * radius;
                Vector3 candidate =
                    center + new Vector3(offset.x, 0f, offset.y);

                NavMeshHit hit;

                if (NavMesh.SamplePosition(
                        candidate,
                        out hit,
                        3f,
                        NavMesh.AllAreas))
                {
                    position = hit.position;
                    return true;
                }
            }

            position = Vector3.zero;
            return false;
        }

        static void SetMoving(Npc npc, bool moving)
        {
            npc.player.isMoving = moving;
            npc.player.ApplyAnimationState();
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(transform.position, spawnRadius);
        }
    }
}