using System;

namespace Delivery3
{
    public class RenderClock
    {
        public const float DelayTicks = 2f;

        public float renderTick;
        public int newestTick;
        bool m_initialized;

        public float ShownTick => m_initialized ? Math.Min(renderTick, newestTick) : 0f;
        public bool IsInitialized => m_initialized;

        public void Reset()
        {
            renderTick = 0f;
            newestTick = 0;
            m_initialized = false;
        }

        public void Update(float deltaTime)
        {
            if (!m_initialized) return;
            renderTick += deltaTime / Movement.Tick;
        }

        public void OnPacket(int tick)
        {
            if (!m_initialized)
            {
                newestTick = tick;
                renderTick = tick - DelayTicks;
                m_initialized = true;
                return;
            }

            if (tick > newestTick)
                newestTick = tick;

            float target = newestTick - DelayTicks;
            if (Math.Abs(renderTick - target) > 2f)
                renderTick = target;
        }
    }
}