using System.Collections.Generic;
using UnityEngine;

namespace Delivery3
{
    public struct PlayerInput
    {
        public int number;
        public float x;
        public float z;
        public float yaw;
    }

    public static class Movement
    {
        public const float speed = 4f;
        public const float tick = 0.05f;

        public static Vector3 Move(Vector3 position, PlayerInput input)
        {
            Vector3 moveDir = new Vector3(input.x, 0f, input.z);
            if (moveDir.sqrMagnitude > 1f)
                moveDir.Normalize();

            Vector3 worldDir = Quaternion.Euler(0f, input.yaw, 0f) * moveDir;
            return position + worldDir * (speed * tick);
        }
    }

    public class PlayerController : MonoBehaviour
    {
        public static PlayerController LocalInstance { get; private set; }

        public int objectId;

        private Rigidbody m_rb;
        private NetPlayer m_netPlayer;
        private float m_tickTimer;
        private float m_nextShotTime;
        private float m_verticalVelocity = 0f;
        private const float m_gravity = -20f;
        private const float m_jumpForce = 8f;
        private const int MaxStepsPerFrame = 3;
        private const float SnapThresholdSq = 2.25f; // 1.5m
        private const float ReconcileSmooth = 14f;

        private int m_nextInput;
        private readonly List<PlayerInput> m_pending = new List<PlayerInput>();

        void Awake()
        {
            if (LocalInstance == null)
                LocalInstance = this;
        }

        void OnDestroy()
        {
            if (LocalInstance == this)
                LocalInstance = null;
        }

        void Start()
        {
            m_rb = GetComponent<Rigidbody>();
            m_netPlayer = GetComponent<NetPlayer>();
        }

        float FacingYaw()
        {
            CameraControl cam = CameraControl.Instance;
            return cam != null && cam.target == transform ? cam.Yaw : transform.eulerAngles.y;
        }

        void ApplyPositionToBody(Vector3 pos, Quaternion? rot = null)
        {
            if (m_rb != null)
            {
                m_rb.linearVelocity = Vector3.zero;
                m_rb.angularVelocity = Vector3.zero;
                m_rb.position = pos;
                if (rot.HasValue)
                    m_rb.rotation = rot.Value;
            }

            transform.position = pos;
            if (rot.HasValue)
                transform.rotation = rot.Value;
        }

        public PlayerInput Predict(float x, float z, float yaw)
        {
            PlayerInput input = new PlayerInput
            {
                number = m_nextInput++,
                x = x,
                z = z,
                yaw = yaw
            };

            m_pending.Add(input);

            Vector3 currentPos = (m_rb != null) ? m_rb.position : transform.position;
            Vector3 nextPos = Movement.Move(currentPos, input);
            nextPos.y = currentPos.y;

            bool moving = new Vector2(x, z).sqrMagnitude > 0.01f;
            if (m_netPlayer != null && m_netPlayer.isMoving != moving)
            {
                m_netPlayer.isMoving = moving;
                m_netPlayer.ApplyAnimationState();
            }

            Quaternion? targetRot = null;
            if (moving)
            {
                Vector3 moveDir = new Vector3(x, 0f, z).normalized;
                Vector3 worldDir = Quaternion.Euler(0f, yaw, 0f) * moveDir;
                Quaternion desired = Quaternion.LookRotation(worldDir);
                targetRot = Quaternion.Slerp(transform.rotation, desired, 15f * Movement.tick);
            }

            ApplyPositionToBody(nextPos, targetRot);
            return input;
        }

        public void Reconcile(Vector3 serverPosition, int lastInput)
        {
            m_pending.RemoveAll(i => i.number <= lastInput);

            Vector3 currentPos = (m_rb != null) ? m_rb.position : transform.position;
            Vector3 reconciledPos = new Vector3(serverPosition.x, currentPos.y, serverPosition.z);

            foreach (PlayerInput input in m_pending)
            {
                reconciledPos = Movement.Move(reconciledPos, input);
                reconciledPos.y = currentPos.y;
            }

            float errSq = (reconciledPos - currentPos).sqrMagnitude;
            if (errSq <= 0.0001f)
                return;

            if (errSq > SnapThresholdSq)
            {
                ApplyPositionToBody(reconciledPos);
            }
            else
            {
                float t = Mathf.Clamp01(ReconcileSmooth * Time.deltaTime);
                Vector3 blended = Vector3.Lerp(currentPos, reconciledPos, t);
                ApplyPositionToBody(blended);
            }
        }

        void Update()
        {
            if (LobbyGUI.NeedsSession()) return;
            if (m_netPlayer != null && m_netPlayer.isDead) return;

            LocalInstance = this;

            LobbySession session = LobbySession.Instance;
            LobbyClient client = session.Client;

            if (!GameUI.IsTypingInChat && Application.isFocused && GameUI.ShootRequested)
            {
                GameUI.ShootRequested = false;

                string myName = client.userName;
                string currentRole = "Chased";
                PlayerDTO2 data;
                if (client.Teams.TryGetValue(myName, out data) && !string.IsNullOrEmpty(data.playerRole))
                {
                    currentRole = data.playerRole;
                }

                if (currentRole == "Hunter" && Time.time >= m_nextShotTime)
                {
                    m_nextShotTime = Time.time + NetBullet.Cooldown;

                    if (m_netPlayer != null)
                        m_netPlayer.TriggerShootAnimation();

                    Vector3 spawnPos = transform.position + transform.forward * 0.8f;
                    Vector3 shootDir = transform.forward;

                    GameManager.Instance.SpawnAndSendBullet(session, client, objectId, spawnPos, shootDir);
                }
            }
            else if (!Application.isFocused)
            {
                GameUI.ShootRequested = false;
            }

            m_tickTimer += Mathf.Min(Time.deltaTime, Movement.tick * MaxStepsPerFrame);
            int steps = 0;
            while (m_tickTimer >= Movement.tick && steps < MaxStepsPerFrame)
            {
                m_tickTimer -= Movement.tick;
                steps++;
                StepClientTick(session, client);
            }

            if (m_tickTimer >= Movement.tick)
                m_tickTimer = 0f;
        }

        void StepClientTick(LobbySession session, LobbyClient client)
        {
            float h = 0f;
            float v = 0f;

            if (!GameUI.IsTypingInChat && Application.isFocused)
            {
                if (GameUI.MoveW) v += 1f;
                if (GameUI.MoveS) v -= 1f;
                if (GameUI.MoveA) h -= 1f;
                if (GameUI.MoveD) h += 1f;
            }

            PlayerInput input = Predict(h, v, FacingYaw());

            Vector3 sendPos = (m_rb != null) ? m_rb.position : transform.position;
            float sendYaw = transform.eulerAngles.y;

            if (session.IsHost)
            {
                session.Server.UpdateTransformFromHost(objectId, sendPos, sendYaw, input.number);
            }
            else if (client != null)
            {
                byte[] packet = Messages.Transform(objectId, sendPos, sendYaw, input.number);
                client.SendCustomBytes(packet);
            }
        }

        void FixedUpdate()
        {
            if (LobbyGUI.NeedsSession() || GameUI.IsTypingInChat || !Application.isFocused) return;

            if (m_netPlayer != null && m_netPlayer.isDead)
            {
                if (m_rb != null)
                {
                    m_rb.linearVelocity = Vector3.zero;
                    m_rb.angularVelocity = Vector3.zero;
                }
                return;
            }

            Vector3 currentPos = (m_rb != null) ? m_rb.position : transform.position;

            if (GameUI.JumpRequested && currentPos.y <= 0.51f)
            {
                m_verticalVelocity = m_jumpForce;
                GameUI.JumpRequested = false;
            }

            if (currentPos.y > 0.5f || m_verticalVelocity != 0f)
            {
                m_verticalVelocity += m_gravity * Time.fixedDeltaTime;
                currentPos.y += m_verticalVelocity * Time.fixedDeltaTime;

                if (currentPos.y <= 0.5f)
                {
                    currentPos.y = 0.5f;
                    m_verticalVelocity = 0f;
                }

                ApplyPositionToBody(currentPos);
            }
            else if (m_rb != null)
            {
                m_rb.linearVelocity = Vector3.zero;
                m_rb.angularVelocity = Vector3.zero;
            }
        }
    }
}