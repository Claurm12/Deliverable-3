using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Delivery3
{
    public class ReplicationManagerClient : MonoBehaviour
    {
        public static int CurrentPacketTick { get; private set; }

        [Header("0 = Hunter | 1..N = Chased Prefabs (same order as LobbyServer)")]
        [SerializeField] List<GameObject> m_prefabs = new List<GameObject>();

        LinkingContext m_linking;
        readonly RenderClock m_clock = new RenderClock();
        int m_lastSequence = -1;
        int m_localId;

        public float ShownTick => m_clock.ShownTick;

        public void ResetState()
        {
            m_lastSequence = -1;
            m_localId = 0;
            CurrentPacketTick = 0;
            m_clock.Reset();
        }

        public void SetLocalId(int id)
        {
            m_localId = id;

            if (m_linking != null)
            {
                GameObject localGo = m_linking.Find(m_localId);

                NetPlayer localNp =
                    localGo != null
                        ? localGo.GetComponent<NetPlayer>()
                        : null;

                if (localNp != null)
                    localNp.SetIsLocalPlayer(true);

                NetObject localNetObj =
                    localGo != null
                        ? localGo.GetComponent<NetObject>()
                        : null;

                if (localNetObj != null)
                    localNetObj.EnableRemoteInterpolation(false);
            }
        }

        public void Init(
            LinkingContext linking,
            List<GameObject> prefabs = null)
        {
            m_linking = linking;

            if (prefabs != null && prefabs.Count > 0)
                m_prefabs = prefabs;
        }

        void Update()
        {
            m_clock.Update(Time.deltaTime);

            if (m_linking == null)
                return;

            float shownTick = m_clock.ShownTick;

            foreach (int id in m_linking.Ids)
            {
                if (id == m_localId)
                    continue;

                GameObject go = m_linking.Find(id);
                if (go == null)
                    continue;

                NetObject netObj = go.GetComponent<NetObject>();
                if (netObj != null)
                    netObj.ApplyInterpolation(shownTick);
            }
        }

        public void ReadPacket(BinaryReader reader)
        {
            int sequence = reader.ReadInt32();

            if (sequence <= m_lastSequence)
                return;

            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != LobbySession.GameScene)
                return;

            m_lastSequence = sequence;
            CurrentPacketTick = sequence;
            m_clock.OnPacket(sequence);

            int count = reader.ReadInt32();

            for (int i = 0; i < count; i++)
            {
                int id = reader.ReadInt32();

                ReplicationAction action =
                    (ReplicationAction)reader.ReadByte();

                GameObject go = m_linking.Find(id);

                if (action == ReplicationAction.Destroy)
                {
                    if (go != null)
                    {
                        Destroy(go);
                        m_linking.Unregister(id);
                    }

                    continue;
                }

                byte type = reader.ReadByte();

                if (go != null)
                {
                    NetObject existingNetObj = go.GetComponent<NetObject>();

                    if (existingNetObj != null &&
                        existingNetObj.type != type)
                    {
                        Vector3 oldPos = go.transform.position;
                        Quaternion oldRot = go.transform.rotation;

                        Destroy(go);
                        m_linking.Unregister(id);

                        go = InstantiatePrefab(id, type);

                        if (go != null)
                        {
                            go.transform.position = oldPos;
                            go.transform.rotation = oldRot;
                        }
                    }
                }

                if (go == null)
                {
                    go = InstantiatePrefab(id, type);

                    if (go == null)
                        continue;
                }

                NetObject target = go.GetComponent<NetObject>();

                if (target == null)
                    continue;

                bool isRemote = id != m_localId;
                target.EnableRemoteInterpolation(isRemote);

                Vector3 keepPos = go.transform.position;
                Quaternion keepRot = go.transform.rotation;

                NetPlayer netPlayer = target as NetPlayer;

                if (netPlayer != null)
                    netPlayer.SetIsLocalPlayer(!isRemote);

                bool keepIsMoving =
                    netPlayer != null && netPlayer.isMoving;

                int keepShotCount =
                    netPlayer != null ? netPlayer.shotCount : 0;

                target.Read(reader);

                if (!isRemote)
                {
                    go.transform.position = keepPos;
                    go.transform.rotation = keepRot;

                    if (netPlayer != null)
                    {
                        netPlayer.isMoving = keepIsMoving;
                        netPlayer.shotCount = keepShotCount;
                        netPlayer.ApplyAnimationState();

                        PlayerController localCtrl = go.GetComponent<PlayerController>();
                        if (localCtrl != null)
                            localCtrl.Reconcile(target.LogicPosition, target.AuthoritativeYaw, netPlayer.lastInput);
                    }
                }
            }
        }

        private GameObject InstantiatePrefab(int id, byte type)
        {
            if (type == TaskMatch.TypeId)
            {
                TaskMatch tasks = FindObjectOfType<TaskMatch>();

                if (tasks == null)
                {
                    GameObject state = new GameObject("TaskMatch");
                    tasks = state.AddComponent<TaskMatch>();
                }

                tasks.id = id;
                tasks.type = type;
                m_linking.Register(tasks.gameObject, id);
                return tasks.gameObject;
            }

            if (type == NetBullet.TypeId)
            {
                NetBullet bullet =
                    NetBullet.CreateVisual(Vector3.zero, 0f, false);

                bullet.id = id;
                bullet.replicaLinking = m_linking;
                m_linking.Register(bullet.gameObject, id);
                return bullet.gameObject;
            }

            if (m_prefabs == null || m_prefabs.Count == 0)
            {
                Debug.LogError("[REPL CLIENT] No prefabs configured.");
                return null;
            }

            int index =
                type < m_prefabs.Count && m_prefabs[type] != null
                    ? type
                    : 0;

            GameObject go = Instantiate(m_prefabs[index]);
            NetObject no = go.GetComponent<NetObject>();

            if (no == null)
                no = go.AddComponent<NetPlayer>();

            no.id = id;
            no.type = (byte)index;
            bool isRemote = id != m_localId;
            no.EnableRemoteInterpolation(isRemote);

            NetPlayer np = no as NetPlayer;

            if (np != null)
                np.SetIsLocalPlayer(!isRemote);

            if (isRemote)
            {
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
            }

            m_linking.Register(go, id);
            return go;
        }
    }
}