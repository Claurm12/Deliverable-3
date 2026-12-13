using System.IO;
using UnityEngine;

namespace Delivery3
{
    public class NetObject : MonoBehaviour
    {
        public int id;
        public byte type;

        public virtual bool InterpolateTransform => true;

        public Vector3 AuthoritativePosition { get; set; }
        public float AuthoritativeYaw { get; set; }
        public bool HasAuthoritativeState { get; set; }

        readonly SnapshotBuffer m_snapshots = new SnapshotBuffer(20);
        protected bool m_useInterpolation;
        protected bool m_isLocalControlled;
        bool m_hasFirstSnapshot;

        public Vector3 LogicPosition => HasAuthoritativeState ? AuthoritativePosition : transform.position;

        public void SetLocalControlled(bool isLocal)
        {
            m_isLocalControlled = isLocal;
            if (m_isLocalControlled)
                EnableRemoteInterpolation(false);
        }

        public void EnableRemoteInterpolation(bool enabled)
        {
            bool shouldInterpolate = enabled && InterpolateTransform && !m_isLocalControlled;
            if (m_useInterpolation == shouldInterpolate)
                return;

            m_useInterpolation = shouldInterpolate;
            if (!m_useInterpolation)
            {
                m_snapshots.Clear();
                m_hasFirstSnapshot = false;
            }
        }

        public void RecordSnapshot(int tick, Vector3 pos, float yaw)
        {
            if (!m_useInterpolation)
                return;

            m_snapshots.Add(tick, pos, yaw);

            if (!m_hasFirstSnapshot)
            {
                m_hasFirstSnapshot = true;
                transform.position = pos;
                transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            }
        }

        public void ApplyInterpolation(float shownTick)
        {
            if (!m_useInterpolation || !m_hasFirstSnapshot)
                return;

            if (m_snapshots.TrySample(shownTick, out Vector3 pos, out float yaw))
            {
                transform.position = pos;
                transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            }
        }

        public virtual void Write(BinaryWriter writer)
        {
            Vector3 pos = LogicPosition;
            float yaw = HasAuthoritativeState ? AuthoritativeYaw : transform.eulerAngles.y;

            writer.Write(pos.x);
            writer.Write(pos.y);
            writer.Write(pos.z);
            writer.Write(yaw);
        }

        public virtual void Read(BinaryReader reader)
        {
            Vector3 pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            float yaw = reader.ReadSingle();

            AuthoritativePosition = pos;
            AuthoritativeYaw = yaw;
            HasAuthoritativeState = true;

            if (m_isLocalControlled)
            {
                return;
            }

            if (m_useInterpolation)
            {
                int tick = ReplicationManagerClient.CurrentPacketTick;
                RecordSnapshot(tick, pos, yaw);
            }
            else
            {
                transform.position = pos;
                transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            }
        }

        public static int ComputeId(string value)
        {
            unchecked
            {
                const int fnvPrime = 16777619;
                int hash = (int)2166136261;
                if (value == null) return hash;
                for (int i = 0; i < value.Length; i++)
                {
                    hash ^= value[i];
                    hash *= fnvPrime;
                }
                return hash;
            }
        }
    }
}