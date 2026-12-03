using System;
using System.Collections.Generic;
using UnityEngine;

namespace Delivery3
{
    public class NetworkSimulator : MonoBehaviour
    {
        struct QueuedPayload
        {
            public float deliverAt;
            public object target;
            public byte[] data;
        }

        [Header("Simulated Network Conditions")]
        [Range(0f, 1000f)]
        public float latencyMs = 0f;

        [Range(0f, 300f)]
        public float jitterMs = 0f;

        [Range(0f, 100f)]
        public float packetLossPercent = 0f;

        public int SentPackets { get; private set; }
        public int DroppedPackets { get; private set; }
        public int DeliveredPackets { get; private set; }

        public float ActualLossPercent =>
            SentPackets > 0 ? (DroppedPackets * 100f) / SentPackets : 0f;

        readonly System.Random m_rng = new System.Random();
        readonly List<QueuedPayload> m_queue = new List<QueuedPayload>();
        readonly List<QueuedPayload> m_readyBuffer = new List<QueuedPayload>();
        readonly object m_lock = new object();

        public static NetworkSimulator CreateDedicated(GameObject host)
        {
            GameObject targetGo = host != null ? host : new GameObject("NetworkSimulator");
            return targetGo.AddComponent<NetworkSimulator>();
        }

        public static void SetPresetAll(float latency, float jitter, float lossPercent)
        {
            NetworkSimulator[] sims = FindObjectsOfType<NetworkSimulator>();
            for (int i = 0; i < sims.Length; i++)
                sims[i].SetPreset(latency, jitter, lossPercent);
        }

        public static void ResetStatsAll()
        {
            NetworkSimulator[] sims = FindObjectsOfType<NetworkSimulator>();
            for (int i = 0; i < sims.Length; i++)
                sims[i].ResetStats();
        }

        public void SetPreset(float latency, float jitter, float lossPercent)
        {
            latencyMs = Mathf.Clamp(latency, 0f, 1000f);
            jitterMs = Mathf.Clamp(jitter, 0f, 300f);
            packetLossPercent = Mathf.Clamp(lossPercent, 0f, 100f);
            if (latencyMs <= 0.001f && jitterMs <= 0.001f)
                ClearQueue();
        }

        public void ResetStats()
        {
            SentPackets = 0;
            DroppedPackets = 0;
            DeliveredPackets = 0;
        }

        public void ClearQueue()
        {
            lock (m_lock)
            {
                m_queue.Clear();
            }
            m_readyBuffer.Clear();
        }

        static bool IsCriticalControlPacket(byte[] data)
        {
            if (data == null || data.Length < 1)
                return true;

            if ((MsgType)data[0] != MsgType.Text)
                return false;

            try
            {
                string text;
                PlayerDTO2 dto;
                if (Messages.Read(data, out text, out dto) == MsgType.Text && !string.IsNullOrEmpty(text))
                {
                    return text.StartsWith("PING:") ||
                           text.StartsWith("PONG:") ||
                           text.StartsWith("LEAVE:") ||
                           text.StartsWith("KICKED:") ||
                           text.StartsWith("ERROR:");
                }
            }
            catch
            {
                return false;
            }

            return false;
        }

        public void Enqueue(byte[] data, object target, Action<object, byte[]> dispatch)
        {
            if (data == null || dispatch == null)
                return;

            SentPackets++;

            bool allowDrop = !IsCriticalControlPacket(data);
            if (allowDrop && packetLossPercent > 0f)
            {
                double roll = m_rng.NextDouble() * 100.0;
                if (roll < packetLossPercent)
                {
                    DroppedPackets++;
                    return;
                }
            }

            float jitterOffset = 0f;
            if (jitterMs > 0f)
            {
                float norm = (float)(m_rng.NextDouble() * 2.0 - 1.0);
                jitterOffset = norm * jitterMs;
            }

            float delayMs = Mathf.Max(0f, latencyMs + jitterOffset);

            if (delayMs <= 0.001f)
            {
                DeliveredPackets++;
                dispatch(target, data);
                return;
            }

            byte[] copy = new byte[data.Length];
            Array.Copy(data, copy, data.Length);

            float deliverAt = Time.realtimeSinceStartup + (delayMs / 1000f);

            lock (m_lock)
            {
                // Evita acumulación infinita si se satura
                if (m_queue.Count > 512)
                    m_queue.RemoveAt(0);

                m_queue.Add(new QueuedPayload
                {
                    deliverAt = deliverAt,
                    target = target,
                    data = copy
                });
            }
        }

        public void FlushReady(Action<object, byte[]> dispatch)
        {
            if (dispatch == null)
                return;

            float now = Time.realtimeSinceStartup;
            m_readyBuffer.Clear();

            lock (m_lock)
            {
                for (int i = m_queue.Count - 1; i >= 0; i--)
                {
                    if (m_queue[i].deliverAt <= now)
                    {
                        m_readyBuffer.Add(m_queue[i]);
                        m_queue.RemoveAt(i);
                    }
                }
            }

            // Mantener el orden cronológico de entrega
            if (m_readyBuffer.Count > 1)
                m_readyBuffer.Sort((a, b) => a.deliverAt.CompareTo(b.deliverAt));

            for (int i = 0; i < m_readyBuffer.Count; i++)
            {
                DeliveredPackets++;
                dispatch(m_readyBuffer[i].target, m_readyBuffer[i].data);
            }
        }
    }
}