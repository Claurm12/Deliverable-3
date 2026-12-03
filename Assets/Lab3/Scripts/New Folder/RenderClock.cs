using UnityEngine;

namespace Delivery3
{
    public class RenderClock
    {
        public const float TickDuration = 0.05f;
        public const float DelayTicks = 2f;

        public float RenderTick { get; private set; }
        public int NewestTick { get; private set; }
        public float ShownTick => Mathf.Min(RenderTick, NewestTick);

        bool m_hasPacket;

        public void Reset()
        {
            RenderTick = 0f;
            NewestTick = 0;
            m_hasPacket = false;
        }

        public void OnPacket(int tick)
        {
            NewestTick = tick;
            float target = tick - DelayTicks;

            if (!m_hasPacket || Mathf.Abs(RenderTick - target) > DelayTicks)
            {
                RenderTick = target;
                m_hasPacket = true;
            }
        }

        public void Update(float deltaTime)
        {
            if (!m_hasPacket)
                return;

            RenderTick += deltaTime / TickDuration;
        }
    }
}