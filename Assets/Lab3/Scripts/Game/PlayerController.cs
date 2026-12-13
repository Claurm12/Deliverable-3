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
        public bool jump;
    }

    public struct MovementState
    {
        public Vector3 position;
        public float yaw;
        public float verticalVelocity;
    }

    public static class Movement
    {
        public const float Speed = 4f;
        public const float Tick = 0.05f;
        public const float Gravity = -20f;
        public const float JumpForce = 8f;
        public const float GroundY = 0.5f;

        public static MovementState Step(MovementState state, PlayerInput input)
        {
            Vector3 moveDir = new Vector3(input.x, 0f, input.z);
            bool moving = moveDir.sqrMagnitude > 0.01f;

            if (moveDir.sqrMagnitude > 1f)
                moveDir.Normalize();

            Vector3 worldDir = Quaternion.Euler(0f, input.yaw, 0f) * moveDir;
            state.position += worldDir * (Speed * Tick);

            if (input.jump && state.position.y <= GroundY + 0.01f)
                state.verticalVelocity = JumpForce;

            if (state.position.y > GroundY || state.verticalVelocity != 0f)
            {
                state.verticalVelocity += Gravity * Tick;
                state.position.y += state.verticalVelocity * Tick;

                if (state.position.y <= GroundY)
                {
                    state.position.y = GroundY;
                    state.verticalVelocity = 0f;
                }
            }

            if (moving)
            {
                Quaternion currentRot = Quaternion.Euler(0f, state.yaw, 0f);
                Quaternion desiredRot = Quaternion.LookRotation(worldDir);
                state.yaw = Quaternion.Slerp(currentRot, desiredRot, 15f * Tick).eulerAngles.y;
            }

            return state;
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
        private float m_verticalVelocity;
        private const int MaxStepsPerFrame = 3;
        private const int MaxRedundantInputs = 15;
        private const float DeadzoneSq = 0.02f;
        private const float SnapThresholdSq = 9.0f;
        private const float ReconcileSmooth = 10f;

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

        void ApplyStateToBody(Vector3 pos, float yaw)
        {
            Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
            if (m_rb != null)
            {
                m_rb.linearVelocity = Vector3.zero;
                m_rb.angularVelocity = Vector3.zero;
                m_rb.position = pos;
                m_rb.rotation = rot;
            }

            transform.position = pos;
            transform.rotation = rot;
        }

        public PlayerInput Predict(float x, float z, float yaw, bool jump)
        {
            PlayerInput input = new PlayerInput
            {
                number = m_nextInput++,
                x = x,
                z = z,
                yaw = yaw,
                jump = jump
            };

            m_pending.Add(input);
            if (m_pending.Count > 60)
                m_pending.RemoveAt(0);

            MovementState current = new MovementState
            {
                position = (m_rb != null) ? m_rb.position : transform.position,
                yaw = transform.eulerAngles.y,
                verticalVelocity = m_verticalVelocity
            };

            MovementState next = Movement.Step(current, input);
            m_verticalVelocity = next.verticalVelocity;

            bool moving = new Vector2(x, z).sqrMagnitude > 0.01f;
            if (m_netPlayer != null && m_netPlayer.isMoving != moving)
            {
                m_netPlayer.isMoving = moving;
                m_netPlayer.ApplyAnimationState();
            }

            ApplyStateToBody(next.position, next.yaw);
            return input;
        }

        public void Reconcile(Vector3 serverPosition, float serverYaw, int lastInput, float serverVerticalVelocity = 0f)
        {
            if (lastInput < 0)
            {
                if (m_pending.Count == 0)
                {
                    ApplyStateToBody(serverPosition, serverYaw);
                    m_verticalVelocity = serverVerticalVelocity;
                }
                return;
            }

            m_pending.RemoveAll(i => i.number <= lastInput);

            MovementState state = new MovementState
            {
                position = serverPosition,
                yaw = serverYaw,
                verticalVelocity = serverVerticalVelocity
            };

            foreach (PlayerInput input in m_pending)
                state = Movement.Step(state, input);

            Vector3 currentPos = (m_rb != null) ? m_rb.position : transform.position;
            Vector2 horizDelta = new Vector2(state.position.x - currentPos.x, state.position.z - currentPos.z);
            float horizErrSq = horizDelta.sqrMagnitude;

            float vertErr = Mathf.Abs(state.position.y - currentPos.y);

            if (horizErrSq <= DeadzoneSq && vertErr <= 0.15f)
                return;

           float targetY = vertErr > 0.15f ? state.position.y : currentPos.y;
            if (vertErr > 0.15f)
                m_verticalVelocity = state.verticalVelocity;

            if (horizErrSq > SnapThresholdSq)
            {
                ApplyStateToBody(new Vector3(state.position.x, targetY, state.position.z), state.yaw);
            }
            else if (horizErrSq > DeadzoneSq)
            {
                float t = Mathf.Clamp01(ReconcileSmooth * Time.deltaTime);
                float blendedX = Mathf.Lerp(currentPos.x, state.position.x, t);
                float blendedZ = Mathf.Lerp(currentPos.z, state.position.z, t);
                ApplyStateToBody(new Vector3(blendedX, targetY, blendedZ), state.yaw);
            }
            else
            {
                ApplyStateToBody(new Vector3(currentPos.x, targetY, currentPos.z), transform.eulerAngles.y);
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
                if (client.Teams.TryGetValue(myName, out PlayerDTO2 data) && !string.IsNullOrEmpty(data.playerRole))
                    currentRole = data.playerRole;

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

            m_tickTimer += Mathf.Min(Time.deltaTime, Movement.Tick * MaxStepsPerFrame);
            int steps = 0;
            while (m_tickTimer >= Movement.Tick && steps < MaxStepsPerFrame)
            {
                m_tickTimer -= Movement.Tick;
                steps++;
                StepClientTick(session, client);
            }

            if (m_tickTimer >= Movement.Tick)
                m_tickTimer = 0f;
        }

        void StepClientTick(LobbySession session, LobbyClient client)
        {
            float h = 0f;
            float v = 0f;
            bool jump = false;

            if (!GameUI.IsTypingInChat && Application.isFocused)
            {
                if (GameUI.MoveW) v += 1f;
                if (GameUI.MoveS) v -= 1f;
                if (GameUI.MoveA) h -= 1f;
                if (GameUI.MoveD) h += 1f;
                if (GameUI.JumpRequested)
                {
                    jump = true;
                    GameUI.JumpRequested = false;
                }
            }
            else
            {
                GameUI.JumpRequested = false;
            }

            PlayerInput input = Predict(h, v, FacingYaw(), jump);

            if (session.IsHost)
            {
                session.Server.ApplyInputFromHost(objectId, input);
            }
            else if (client != null)
            {
                int start = Mathf.Max(0, m_pending.Count - MaxRedundantInputs);
                List<PlayerInput> batch = m_pending.GetRange(start, m_pending.Count - start);
                byte[] packet = Messages.Input(objectId, batch);
                client.SendCustomBytes(packet);
            }
        }
    }
}