using System.Collections.Generic;
using UnityEngine;

namespace Delivery3
{
    public class SnapshotBuffer
    {
        struct Snapshot
        {
            public int tick;
            public Vector3 position;
            public float yaw;
        }

        readonly int m_capacity;
        readonly List<Snapshot> m_snapshots;

        public SnapshotBuffer(int capacity = 20)
        {
            m_capacity = Mathf.Max(2, capacity);
            m_snapshots = new List<Snapshot>(m_capacity);
        }

        public void Clear()
        {
            m_snapshots.Clear();
        }

        public void Add(int tick, Vector3 position, float yaw)
        {
            if (m_snapshots.Count > 0 && tick <= m_snapshots[m_snapshots.Count - 1].tick)
                return;

            m_snapshots.Add(new Snapshot
            {
                tick = tick,
                position = position,
                yaw = yaw
            });

            while (m_snapshots.Count > m_capacity)
                m_snapshots.RemoveAt(0);
        }

        public bool TrySample(float tick, out Vector3 position, out float yaw)
        {
            position = Vector3.zero;
            yaw = 0f;

            int count = m_snapshots.Count;
            if (count == 0)
                return false;

            if (tick <= m_snapshots[0].tick)
            {
                position = m_snapshots[0].position;
                yaw = m_snapshots[0].yaw;
                return true;
            }

            for (int i = 1; i < count; i++)
            {
                Snapshot b = m_snapshots[i];
                if (b.tick < tick)
                    continue;

                Snapshot a = m_snapshots[i - 1];
                float span = b.tick - a.tick;
                float t = span > 0.0001f ? Mathf.Clamp01((tick - a.tick) / span) : 1f;

                position = Vector3.Lerp(a.position, b.position, t);
                yaw = Mathf.LerpAngle(a.yaw, b.yaw, t);
                return true;
            }

            Snapshot last = m_snapshots[count - 1];
            position = last.position;
            yaw = last.yaw;
            return true;
        }
    }
}