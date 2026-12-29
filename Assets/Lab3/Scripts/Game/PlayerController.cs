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

        const float PlayerRadius = 0.42f;
        const float PlayerHeight = 1.6f;
        const float SkinWidth = 0.03f;

        public static MovementState Step(MovementState state, PlayerInput input)
        {
            Vector3 moveDir = new Vector3(input.x, 0f, input.z);
            bool moving = moveDir.sqrMagnitude > 0.01f;

            if (moveDir.sqrMagnitude > 1f)
                moveDir.Normalize();

            Vector3 worldDir = Quaternion.Euler(0f, input.yaw, 0f) * moveDir;
            Vector3 horizontalDelta = worldDir * (Speed * Tick);

            state.position = MoveHorizontalWithCollisions(state.position, horizontalDelta);

            bool grounded = IsGrounded(state.position, out float groundHeight);
            if (input.jump && grounded && Mathf.Approximately(state.verticalVelocity, 0f))
            {
                state.position.y = groundHeight;
                state.verticalVelocity = JumpForce;
            }

            if (!grounded || state.verticalVelocity != 0f)
            {
                state.verticalVelocity += Gravity * Tick;
                state.position.y += state.verticalVelocity * Tick;

                if (state.verticalVelocity <= 0f && IsGrounded(state.position, out float landHeight) && state.position.y <= landHeight)
                {
                    state.position.y = landHeight;
                    state.verticalVelocity = 0f;
                }
                else if (state.position.y <= GroundY)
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

        static Vector3 MoveHorizontalWithCollisions(Vector3 pos, Vector3 delta)
        {
            float dist = delta.magnitude;
            if (dist < 0.0001f)
                return pos;

            Vector3 dir = delta / dist;
            GetCapsulePoints(pos, out Vector3 p1, out Vector3 p2);

            if (Physics.CapsuleCast(p1, p2, PlayerRadius, dir, out RaycastHit hit, dist + SkinWidth, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                float safeDist = Mathf.Max(0f, hit.distance - SkinWidth);
                pos += dir * safeDist;

                float remaining = dist - safeDist;
                Vector3 slideDir = Vector3.ProjectOnPlane(dir, hit.normal);
                slideDir.y = 0f;

                if (remaining > 0.0001f && slideDir.sqrMagnitude > 0.0001f)
                {
                    slideDir.Normalize();
                    GetCapsulePoints(pos, out p1, out p2);
                    if (!Physics.CapsuleCast(p1, p2, PlayerRadius, slideDir, out RaycastHit hit2, remaining + SkinWidth, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    {
                        pos += slideDir * remaining;
                    }
                    else
                    {
                        pos += slideDir * Mathf.Max(0f, hit2.distance - SkinWidth);
                    }
                }
            }
            else
            {
                pos += delta;
            }

            return pos;
        }

        static bool IsGrounded(Vector3 pos, out float groundY)
        {
            groundY = GroundY;
            Vector3 origin = pos + Vector3.up * 0.6f;

            if (Physics.SphereCast(origin, PlayerRadius * 0.85f, Vector3.down, out RaycastHit hit, 0.75f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                groundY = Mathf.Max(GroundY, hit.point.y);
                return pos.y <= groundY + 0.03f;
            }

            return pos.y <= GroundY + 0.001f;
        }

        static void GetCapsulePoints(Vector3 pos, out Vector3 bottom, out Vector3 top)
        {
            bottom = pos + Vector3.up * (PlayerRadius + 0.35f);
            top = pos + Vector3.up * Mathf.Max(PlayerRadius + 0.4f, PlayerHeight - PlayerRadius);
        }
    }

    public class PlayerController : MonoBehaviour
    {
        public static PlayerController LocalInstance { get; private set; }

        public int objectId;

        [Header("Combat")]
        public Transform muzzlePoint;

        public int PendingCount => m_pending.Count;
        public int CorrectionCount { get; private set; }

        private Rigidbody m_rb;
        private NetPlayer m_netPlayer;
        private float m_tickTimer;
        private float m_nextShotTime;
        private float m_verticalVelocity;

        private Vector3 m_logicPos;
        private Vector3 m_prevLogicPos;
        private Vector3 m_visualErrorOffset;
        private float m_logicYaw;
        private bool m_hasInitializedPos;

        private const int MaxStepsPerFrame = 3;
        private const int MaxRedundantInputs = 20;
        private const float DeadzoneSq = 0.5f;
        private const float VerticalHardSyncThreshold = 1.35f;
        private const float SnapThresholdSq = 9.0f;
        private const float ErrorDecaySpeed = 14f;

        private int m_nextInput;
        private int m_lastReconciledInput = -1;
        private readonly List<PlayerInput> m_pending = new List<PlayerInput>();
        private readonly Dictionary<int, float> m_predictedVelY = new Dictionary<int, float>();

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
            if (m_netPlayer != null)
                m_netPlayer.SetIsLocalPlayer(true);

            if (muzzlePoint == null)
                muzzlePoint = FindMuzzlePointRecursive(transform);

            m_logicPos = transform.position;
            m_prevLogicPos = m_logicPos;
            m_logicYaw = transform.eulerAngles.y;
            m_hasInitializedPos = true;
        }

        static Transform FindMuzzlePointRecursive(Transform root)
        {
            string[] candidates = { "MuzzlePoint", "Muzzle", "FirePoint", "CanonTip", "CannonTip" };
            Transform[] all = root.GetComponentsInChildren<Transform>(true);

            for (int i = 0; i < candidates.Length; i++)
            {
                for (int j = 0; j < all.Length; j++)
                {
                    if (all[j] != root && all[j].name == candidates[i])
                        return all[j];
                }
            }

            return null;
        }

        float FacingYaw()
        {
            CameraControl cam = CameraControl.Instance;
            return cam != null && cam.target == transform ? cam.Yaw : transform.eulerAngles.y;
        }

        void ApplyVisualBody(Vector3 pos, float yaw)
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
            if (!m_hasInitializedPos)
            {
                m_logicPos = transform.position;
                m_prevLogicPos = m_logicPos;
                m_logicYaw = transform.eulerAngles.y;
                m_hasInitializedPos = true;
            }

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
            {
                int oldest = m_pending[0].number;
                m_predictedVelY.Remove(oldest);
                m_pending.RemoveAt(0);
            }

            m_prevLogicPos = m_logicPos;

            MovementState current = new MovementState
            {
                position = m_logicPos,
                yaw = m_logicYaw,
                verticalVelocity = m_verticalVelocity
            };

            MovementState next = Movement.Step(current, input);
            m_logicPos = next.position;
            m_logicYaw = next.yaw;
            m_verticalVelocity = next.verticalVelocity;
            m_predictedVelY[input.number] = m_verticalVelocity;

            bool moving = new Vector2(x, z).sqrMagnitude > 0.01f;
            if (m_netPlayer != null && m_netPlayer.isMoving != moving)
            {
                m_netPlayer.isMoving = moving;
                m_netPlayer.ApplyAnimationState();
            }

            return input;
        }

        public void Reconcile(Vector3 serverPosition, float serverYaw, int lastInput)
        {
            if (!m_hasInitializedPos)
            {
                m_logicPos = transform.position;
                m_prevLogicPos = m_logicPos;
                m_logicYaw = transform.eulerAngles.y;
                m_hasInitializedPos = true;
            }

            if (lastInput < 0)
            {
                if (m_pending.Count == 0 && m_lastReconciledInput < 0)
                {
                    m_logicPos = serverPosition;
                    m_prevLogicPos = serverPosition;
                    m_logicYaw = serverYaw;
                    m_verticalVelocity = 0f;
                    m_visualErrorOffset = Vector3.zero;
                    ApplyVisualBody(serverPosition, serverYaw);
                }
                return;
            }

            if (lastInput < m_lastReconciledInput)
                return;

            float baseVelY = 0f;
            if (serverPosition.y > Movement.GroundY + 0.001f && m_predictedVelY.TryGetValue(lastInput, out float savedVelY))
                baseVelY = savedVelY;

            m_lastReconciledInput = lastInput;
            for (int i = m_pending.Count - 1; i >= 0; i--)
            {
                if (m_pending[i].number <= lastInput)
                {
                    m_predictedVelY.Remove(m_pending[i].number);
                    m_pending.RemoveAt(i);
                }
            }

            MovementState state = new MovementState
            {
                position = serverPosition,
                yaw = serverYaw,
                verticalVelocity = baseVelY
            };

            foreach (PlayerInput input in m_pending)
                state = Movement.Step(state, input);

            Vector2 horizDelta = new Vector2(state.position.x - m_logicPos.x, state.position.z - m_logicPos.z);
            float horizErrSq = horizDelta.sqrMagnitude;
            float vertErr = Mathf.Abs(state.position.y - m_logicPos.y);

            if (m_pending.Count == 0)
                m_logicYaw = state.yaw;

            bool fixHorizontal = horizErrSq > DeadzoneSq;
            bool fixVertical = vertErr > VerticalHardSyncThreshold;

            if (!fixHorizontal && !fixVertical)
                return;

            CorrectionCount++;

            float targetY = fixVertical ? state.position.y : m_logicPos.y;
            if (fixVertical)
                m_verticalVelocity = state.verticalVelocity;

            Vector3 targetLogic = new Vector3(
                fixHorizontal ? state.position.x : m_logicPos.x,
                targetY,
                fixHorizontal ? state.position.z : m_logicPos.z);

            Vector3 delta = targetLogic - m_logicPos;
            m_logicPos = targetLogic;
            m_prevLogicPos += delta;

            if (horizErrSq > SnapThresholdSq)
            {
                m_visualErrorOffset = Vector3.zero;
                m_logicYaw = state.yaw;
            }
            else
            {
                m_visualErrorOffset.x -= delta.x;
                m_visualErrorOffset.y = 0f;
                m_visualErrorOffset.z -= delta.z;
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

                    AudioManager am = AudioManager.Instance;
                    if (am != null)
                        am.Play2D(am.shoot, 0.9f, Random.Range(0.95f, 1.05f));

                    Vector3 spawnPos = muzzlePoint != null
                        ? muzzlePoint.position
                        : transform.TransformPoint(new Vector3(0f, 1.2f, 0.9f));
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

            if (m_hasInitializedPos)
            {
                m_visualErrorOffset = Vector3.Lerp(m_visualErrorOffset, Vector3.zero, ErrorDecaySpeed * Time.deltaTime);
                if (m_visualErrorOffset.sqrMagnitude < 0.0001f)
                    m_visualErrorOffset = Vector3.zero;

                float alpha = Mathf.Clamp01(m_tickTimer / Movement.Tick);
                Vector3 renderPos = Vector3.Lerp(m_prevLogicPos, m_logicPos, alpha) + m_visualErrorOffset;
                ApplyVisualBody(renderPos, m_logicYaw);
            }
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