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
            if (tick > NewestTick)
                NewestTick = tick;

            float target = NewestTick - DelayTicks;

            if (!m_hasPacket)
            {
                RenderTick = target;
                m_hasPacket = true;
                return;
            }

            float diff = target - RenderTick;
            if (Mathf.Abs(diff) > DelayTicks * 2.5f)
            {
                RenderTick = Mathf.Lerp(RenderTick, target, 0.35f);
            }
        }

        public void Update(float deltaTime)
        {
            if (!m_hasPacket)
                return;

            float target = NewestTick - DelayTicks;
            float desiredSpeed = 1f;

            float error = target - RenderTick;
            if (Mathf.Abs(error) > 0.1f)
            {
                desiredSpeed = Mathf.Clamp(1f + error * 0.25f, 0.75f, 1.25f);
            }

            RenderTick += (deltaTime / TickDuration) * desiredSpeed;

            if (RenderTick > NewestTick)
                RenderTick = NewestTick;
        }
    }
}