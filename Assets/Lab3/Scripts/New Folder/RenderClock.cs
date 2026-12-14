using System;

namespace Delivery3
{
    public class RenderClock
    {
        public const float DelayTicks = 3.5f;

        public float renderTick;
        public int newestTick;
        bool m_initialized;

        public float ShownTick => m_initialized ? Math.Min(renderTick, newestTick + 1.5f) : 0f;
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

            float dtTicks = deltaTime / Movement.Tick;
            float target = newestTick - DelayTicks;
            float drift = target - renderTick;

            if (Math.Abs(drift) > 5f)
            {
                renderTick = target;
            }
            else
            {
                // Ajuste suave de velocidad (+/- 15%) para absorber jitter sin saltos bruscos
                float rateAdjustment = Math.Max(-0.15f, Math.Min(0.15f, drift * 0.1f));
                renderTick += dtTicks * (1f + rateAdjustment);
            }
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
            if (Math.Abs(renderTick - target) > 5f)
                renderTick = target;
        }
    }
}