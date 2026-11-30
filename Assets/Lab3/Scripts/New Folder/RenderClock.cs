using System;
using UnityEngine;

namespace Delivery3
{
    public class RenderClock
    {
        public const float TickDuration = 0.05f;
        public const float InterpolationDelayTicks = 2f;

        public float RenderTick { get; private set; }
        public int NewestTick { get; private set; }
        public bool HasPackets { get; private set; }

        public float ShownTick => HasPackets ? Math.Min(RenderTick, NewestTick) : 0f;

        public void Reset()
        {
            RenderTick = 0f;
            NewestTick = 0;
            HasPackets = false;
        }

        public void Update(float deltaTime)
        {
            if (!HasPackets)
                return;

            RenderTick += deltaTime / TickDuration;
        }

        public void OnPacket(int tick)
        {
            if (!HasPackets)
            {
                NewestTick = tick;
                RenderTick = tick - InterpolationDelayTicks;
                HasPackets = true;
                return;
            }

            if (tick > NewestTick)
                NewestTick = tick;

            float target = tick - InterpolationDelayTicks;
            if (Mathf.Abs(RenderTick - target) > InterpolationDelayTicks * 2f)
                RenderTick = target;
        }
    }
}