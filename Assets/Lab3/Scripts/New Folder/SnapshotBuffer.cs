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

        readonly List<Snapshot> m_states = new List<Snapshot>();
        readonly int m_maxSamples;

        public SnapshotBuffer(int maxSamples = 20)
        {
            m_maxSamples = Mathf.Max(2, maxSamples);
        }

        public void Clear()
        {
            m_states.Clear();
        }

        public void Add(int tick, Vector3 position, float yaw)
        {
            if (m_states.Count > 0 && tick <= m_states[m_states.Count - 1].tick)
                return;

            m_states.Add(new Snapshot
            {
                tick = tick,
                position = position,
                yaw = yaw
            });

            while (m_states.Count > m_maxSamples)
                m_states.RemoveAt(0);
        }

        public bool TrySample(float tick, out Vector3 position, out float yaw)
        {
            if (m_states.Count == 0)
            {
                position = Vector3.zero;
                yaw = 0f;
                return false;
            }

            if (tick <= m_states[0].tick)
            {
                position = m_states[0].position;
                yaw = m_states[0].yaw;
                return true;
            }

            for (int i = 1; i < m_states.Count; i++)
            {
                if (m_states[i].tick < tick)
                    continue;

                Snapshot a = m_states[i - 1];
                Snapshot b = m_states[i];

                float span = b.tick - a.tick;
                float t = span > 0f ? Mathf.Clamp01((tick - a.tick) / span) : 1f;

                position = Vector3.Lerp(a.position, b.position, t);
                yaw = Mathf.LerpAngle(a.yaw, b.yaw, t);
                return true;
            }

            Snapshot last = m_states[m_states.Count - 1];
            position = last.position;
            yaw = last.yaw;
            return true;
        }
    }
}