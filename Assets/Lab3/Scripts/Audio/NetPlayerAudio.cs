using UnityEngine;

namespace Delivery3
{
    
    [RequireComponent(typeof(NetPlayer))]
    public class NetPlayerAudio : MonoBehaviour
    {
        public float stepInterval = 0.33f;
        public float jumpSpeedThreshold = 2.5f;
        public float minAirTime = 0.25f;

        NetPlayer m_player;
        int m_lastShotCount;
        int m_lastHealth;
        bool m_lastDead;
        float m_lastY;
        float m_smoothVy;
        bool m_inAir;
        float m_airSince;
        float m_stepTimer;

        void Start()
        {
            m_player = GetComponent<NetPlayer>();
            m_lastShotCount = m_player.shotCount;
            m_lastHealth = m_player.health;
            m_lastDead = m_player.isDead;
            m_lastY = transform.position.y;
        }

        bool IsLocal
        {
            get
            {
                PlayerController local = PlayerController.LocalInstance;
                return local != null && local.gameObject == gameObject;
            }
        }

        void Update()
        {
            AudioManager am = AudioManager.Instance;
            if (am == null || m_player == null) return;

            Vector3 pos = transform.position;

            //shotcount
            if (m_player.shotCount > m_lastShotCount && !m_player.isDead)
                am.PlayAt(am.shoot, pos + Vector3.up, 1f, 0.05f);
            m_lastShotCount = m_player.shotCount;

            // wound
            if (m_player.health < m_lastHealth && !m_player.isDead)
                am.PlayAt(am.hurt, pos + Vector3.up, 1f, 0.05f);
            m_lastHealth = m_player.health;

            // death
            if (m_player.isDead && !m_lastDead)
                am.PlayAt(am.death, pos + Vector3.up, 1f);
            m_lastDead = m_player.isDead;

            if (m_player.isDead)
            {
                m_lastY = pos.y;
                return;
            }

            //jumps and lands
            float dt = Mathf.Max(Time.deltaTime, 0.0001f);
            float vy = (pos.y - m_lastY) / dt;
            m_lastY = pos.y;
            m_smoothVy = Mathf.Lerp(m_smoothVy, vy, 0.5f);

            if (!m_inAir && m_smoothVy > jumpSpeedThreshold)
            {
                m_inAir = true;
                m_airSince = Time.time;
                am.PlayAt(am.jump, pos, IsLocal ? 0.8f : 0.5f, 0.06f);
            }
            else if (m_inAir && Time.time - m_airSince > minAirTime && Mathf.Abs(m_smoothVy) < 0.3f)
            {
                m_inAir = false;
                am.PlayAt(am.land, pos, IsLocal ? 0.8f : 0.5f, 0.06f);
            }
            else if (m_inAir && Time.time - m_airSince > 3f)
            {
                m_inAir = false; 
            }

            // stepping
            if (m_player.isMoving && !m_inAir)
            {
                m_stepTimer -= Time.deltaTime;
                if (m_stepTimer <= 0f)
                {
                    m_stepTimer = stepInterval;
                    am.PlayRandomAt(am.footsteps, pos, IsLocal ? 0.6f : am.otherFootstepVolume);
                }
            }
            else
            {
                m_stepTimer = 0.05f;
            }
        }
    }
}
