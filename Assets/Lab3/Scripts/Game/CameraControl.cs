using UnityEngine;
using UnityEngine.InputSystem;

namespace Delivery3
{
    public class CameraControl : MonoBehaviour
    {
        public static CameraControl Instance { get; private set; }

        [HideInInspector]
        public Transform target;

        public float distance = 6.5f;
        public float minDistance = 3.0f;
        public float maxDistance = 10.0f;
        public float zoomSpeed = 2.0f;

        public float lookAtHeight = 1.45f;
        public float positionSmooth = 16f;
        public float mouseSensitivity = 0.25f;
        public float minPitch = -10f;
        public float maxPitch = 60f;
        public float collisionRadius = 0.25f;

        float m_yaw;
        float m_pitch = 16f;
        float m_currentDistance;
        bool m_initialized;

        public float Yaw => m_yaw;

        void Awake()
        {
            if (Instance == null)
                Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }

        void Start()
        {
            m_currentDistance = distance;
        }

        void LateUpdate()
        {
            if (target == null)
            {
                FindLocalPlayer();
                if (target == null)
                    return;
            }

            if (!m_initialized)
            {
                m_yaw = target.eulerAngles.y;
                m_currentDistance = distance;
                m_initialized = true;
            }

            Vector2 drag = GameUI.ConsumeCameraDrag();
            if (GameUI.IsRotatingCamera && drag.sqrMagnitude > 0.0001f)
            {
                m_yaw += drag.x * mouseSensitivity;
                m_pitch = Mathf.Clamp(m_pitch - drag.y * mouseSensitivity, minPitch, maxPitch);
            }

            Keyboard kb = Keyboard.current;
            if (kb != null && !GameUI.IsTypingInChat && Application.isFocused)
            {
                if (kb.cKey.wasPressedThisFrame)
                {
                    m_yaw = target.eulerAngles.y;
                    m_pitch = 16f;
                }
            }

            Mouse mouse = Mouse.current;
            if (mouse != null && !GameUI.IsTypingInChat && Application.isFocused)
            {
                float scrollY = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scrollY) > 0.01f)
                {
                    distance = Mathf.Clamp(distance - Mathf.Sign(scrollY) * zoomSpeed * 0.5f, minDistance, maxDistance);
                }
            }

            Quaternion orbitRot = Quaternion.Euler(m_pitch, m_yaw, 0f);
            Vector3 pivot = target.position + Vector3.up * lookAtHeight;
            Vector3 backDir = -(orbitRot * Vector3.forward);

            float targetDist = distance;
            if (Physics.SphereCast(pivot, collisionRadius, backDir, out RaycastHit hit, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                targetDist = Mathf.Clamp(hit.distance - 0.1f, 0.8f, distance);
            }

            m_currentDistance = Mathf.Lerp(m_currentDistance, targetDist, positionSmooth * Time.deltaTime);
            Vector3 desiredPos = pivot + backDir * m_currentDistance;

            transform.position = Vector3.Lerp(transform.position, desiredPos, positionSmooth * Time.deltaTime);
            transform.LookAt(pivot);
        }

        void FindLocalPlayer()
        {
            if (PlayerController.LocalInstance != null)
            {
                target = PlayerController.LocalInstance.transform;
                return;
            }

            if (LobbySession.Instance == null || LobbySession.Instance.Client == null)
                return;

            LobbyClient client = LobbySession.Instance.Client;
            int localId = NetObject.ComputeId(client.userName);

            LinkingContext linking = client.GetComponent<LinkingContext>();
            if (linking == null)
                linking = FindObjectOfType<LinkingContext>();

            if (linking != null)
            {
                GameObject go = linking.Find(localId);
                if (go != null)
                    target = go.transform;
            }
        }
    }
}