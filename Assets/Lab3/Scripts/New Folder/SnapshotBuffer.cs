using System.Collections.Generic;
using UnityEngine;

namespace Delivery3
{
    public class SnapshotBuffer
    {
        readonly List<(int tick, Vector3 pos, float yaw)> m_states = new List<(int, Vector3, float)>();
        readonly int m_capacity;
        const float MaxExtrapolationTicks = 1.5f;

        public SnapshotBuffer(int capacity = 25)
        {
            m_capacity = capacity > 0 ? capacity : 25;
        }

        public int Count => m_states.Count;

        public void Clear()
        {
            m_states.Clear();
        }

        public void Add(int tick, Vector3 pos, float yaw)
        {
            if (m_states.Count > 0 && tick <= m_states[m_states.Count - 1].tick)
                return;

            m_states.Add((tick, pos, yaw));
            if (m_states.Count > m_capacity)
                m_states.RemoveAt(0);
        }

        public bool TrySample(float tick, out Vector3 pos, out float yaw)
        {
            if (m_states.Count == 0)
            {
                pos = Vector3.zero;
                yaw = 0f;
                return false;
            }

            if (tick <= m_states[0].tick)
            {
                pos = m_states[0].pos;
                yaw = m_states[0].yaw;
                return true;
            }

            for (int i = 1; i < m_states.Count; i++)
            {
                if (m_states[i].tick < tick) continue;

                var (aTick, aPos, aYaw) = m_states[i - 1];
                var (bTick, bPos, bYaw) = m_states[i];

                float span = bTick - aTick;
                float t = span > 0f ? (tick - aTick) / span : 1f;

                pos = Vector3.Lerp(aPos, bPos, t);
                yaw = Mathf.LerpAngle(aYaw, bYaw, t);
                return true;
            }

            var last = m_states[m_states.Count - 1];

            // Extrapolación corta acotada cuando se pierden paquetes consecutivos
            if (m_states.Count >= 2)
            {
                var prev = m_states[m_states.Count - 2];
                float span = last.tick - prev.tick;
                float extraTicks = Mathf.Clamp(tick - last.tick, 0f, MaxExtrapolationTicks);

                if (span > 0f && extraTicks > 0f)
                {
                    Vector3 velPerTick = (last.pos - prev.pos) / span;
                    pos = last.pos + velPerTick * extraTicks;
                    yaw = last.yaw;
                    return true;
                }
            }

            pos = last.pos;
            yaw = last.yaw;
            return true;
        }

        public Vector3 At(float tick)
        {
            TrySample(tick, out Vector3 pos, out _);
            return pos;
        }
    }
}