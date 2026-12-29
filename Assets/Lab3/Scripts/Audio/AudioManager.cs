using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Delivery3
{
    public class AudioManager : MonoBehaviour
    {
        public static AudioManager Instance { get; private set; }

        [Header("Volume")]
        [Range(0f, 1f)] public float masterVolume = 1f;
        [Range(0f, 1f)] public float musicVolume = 0.25f;
        [Range(0f, 1f)] public float sfxVolume = 0.75f;
        [Range(0f, 1f)] public float uiVolume = 0.6f;

        [Header("Music")]
        public AudioClip gameMusic;
        public float crossfadeSeconds = 1.5f;

        [Header("Interface")]
        public AudioClip uiClick;
        public AudioClip chatMessage;

        [Header("Player n npcs")]
        public AudioClip shoot;
        public AudioClip hurt;
        public AudioClip death;
        public AudioClip jump;
        public AudioClip land;
        public AudioClip[] footsteps;
        [Range(0f, 1f)] public float otherFootstepVolume = 0.05f;

        [Header("Tasks")]
        public AudioClip taskComplete;
        public AudioClip comboOk;
        public AudioClip comboWrong;
        public AudioClip mashTick;
        public AudioClip carAlarmLoop;

        [Header("Events")]
        public AudioClip win;
        public AudioClip lose;

        [Header("3d sound")]
        public float spatialMinDistance = 2f;
        public float spatialMaxDistance = 25f;
        [Min(4)] public int voices = 32;

        AudioSource m_musicA, m_musicB, m_ui, m_2d;
        AudioSource m_currentMusic;
        readonly List<AudioSource> m_pool = new List<AudioSource>();
        int m_nextVoice;
        float m_duck = 1f;
        Coroutine m_fade;
        AudioListener m_ownListener;
        float m_nextScan;
        bool m_mouseDownLastFrame;
        int m_lastChatCount = -1;
        string m_lastChatLine;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (Instance == null && FindAnyObjectByType<AudioManager>() == null)
                new GameObject("AudioManager").AddComponent<AudioManager>();
        }

        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);
            LoadMissingClips();

            m_musicA = NewSource("Music A", true);
            m_musicB = NewSource("Music B", true);
            m_ui = NewSource("UI", false);
            m_2d = NewSource("SFX 2D", false);

            for (int i = 0; i < voices; i++)
            {
                AudioSource s = NewSource("SFX 3D " + i, false);
                s.spatialBlend = 1f;
                s.rolloffMode = AudioRolloffMode.Linear;
                s.minDistance = spatialMinDistance;
                s.maxDistance = spatialMaxDistance;
                s.dopplerLevel = 0f;
                m_pool.Add(s);
            }

            SceneManager.sceneLoaded += OnSceneLoaded;
            OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        }

        void OnDestroy()
        {
            if (Instance != this) return;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            Instance = null;
        }

        AudioSource NewSource(string name, bool loop)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(transform, false);
            AudioSource s = go.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.loop = loop;
            s.spatialBlend = 0f;
            return s;
        }

        void LoadMissingClips()
        {
            gameMusic = Or(gameMusic, "music_game");
            uiClick = Or(uiClick, "ui_click");
            chatMessage = Or(chatMessage, "ui_chat");
            shoot = Or(shoot, "sfx_shoot");
            hurt = Or(hurt, "sfx_hurt");
            death = Or(death, "sfx_death");
            jump = Or(jump, "sfx_jump");
            land = Or(land, "sfx_land");
            taskComplete = Or(taskComplete, "sfx_task_complete");
            comboOk = Or(comboOk, "sfx_combo_ok");
            comboWrong = Or(comboWrong, "sfx_combo_wrong");
            mashTick = Or(mashTick, "sfx_mash");
            carAlarmLoop = Or(carAlarmLoop, "sfx_car_alarm_loop");
            win = Or(win, "sfx_win");
            lose = Or(lose, "sfx_lose");

            if (footsteps == null || footsteps.Length == 0)
            {
                List<AudioClip> steps = new List<AudioClip>();
                for (int i = 1; i <= 8; i++)
                {
                    AudioClip c = Resources.Load<AudioClip>("Audio/sfx_step_" + i);
                    if (c != null) steps.Add(c);
                }
                footsteps = steps.ToArray();
            }
        }

        static AudioClip Or(AudioClip current, string name)
        {
            return current != null ? current : Load(name);
        }

        static AudioClip Load(string name)
        {
            AudioClip c = Resources.Load<AudioClip>("Audio/" + name);
            if (c == null)
                Debug.LogWarning("[Audio] No trobo Resources/Audio/" + name);
            return c;
        }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            bool inGame = scene.name == LobbySession.GameScene;
            if (inGame)
                PlayMusic(gameMusic);
            else
                StopMusic();
            m_duck = 1f;
            m_nextScan = 0f;
        }

        public void PlayMusic(AudioClip clip)
        {
            if (clip == null) return;
            if (m_currentMusic != null && m_currentMusic.clip == clip && m_currentMusic.isPlaying) return;

            if (m_fade != null) { StopCoroutine(m_fade); m_fade = null; }

            AudioSource from = m_currentMusic;
            if (from == null)
            {
                m_musicA.Stop();
                m_musicB.Stop();
            }
            AudioSource to = from == m_musicA ? m_musicB : m_musicA;
            to.clip = clip;
            to.volume = 0f;
            to.Play();
            m_currentMusic = to;

            m_fade = StartCoroutine(Crossfade(from, to));
        }

        public void StopMusic()
        {
            if (m_currentMusic == null) return;
            AudioSource from = m_currentMusic;
            m_currentMusic = null;
            if (m_fade != null) StopCoroutine(m_fade);
            m_fade = StartCoroutine(FadeOut(from));
        }

        IEnumerator FadeOut(AudioSource from)
        {
            float start = from.volume;
            float t = 0f;
            while (t < crossfadeSeconds)
            {
                t += Time.unscaledDeltaTime;
                from.volume = Mathf.Lerp(start, 0f, crossfadeSeconds > 0f ? t / crossfadeSeconds : 1f);
                yield return null;
            }
            from.Stop();
            m_fade = null;
        }

        IEnumerator Crossfade(AudioSource from, AudioSource to)
        {
            float t = 0f;
            float startFrom = from != null ? from.volume : 0f;
            while (t < crossfadeSeconds)
            {
                t += Time.unscaledDeltaTime;
                float k = crossfadeSeconds > 0f ? Mathf.Clamp01(t / crossfadeSeconds) : 1f;
                if (from != null) from.volume = Mathf.Lerp(startFrom, 0f, k);
                to.volume = Mathf.Lerp(0f, MusicTarget, k);
                yield return null;
            }
            if (from != null) from.Stop();
            m_fade = null;
        }

        float MusicTarget => musicVolume * masterVolume * m_duck;

        public void DuckMusic(float level, float seconds)
        {
            StartCoroutine(DuckRoutine(level, seconds));
        }

        IEnumerator DuckRoutine(float level, float seconds)
        {
            m_duck = level;
            yield return new WaitForSecondsRealtime(seconds);
            m_duck = 1f;
        }

        public void PlayUI(AudioClip clip, float volume = 1f)
        {
            if (clip == null) return;
            m_ui.PlayOneShot(clip, Mathf.Clamp01(volume * uiVolume * masterVolume));
        }

        public void Play2D(AudioClip clip, float volume = 1f, float pitch = 1f)
        {
            if (clip == null || m_2d == null) return;
            float vol = Mathf.Clamp01(volume * sfxVolume * masterVolume);
            if (Mathf.Approximately(pitch, 1f))
            {
                m_2d.PlayOneShot(clip, vol);
                return;
            }

            AudioSource s = NextVoice();
            s.spatialBlend = 0f;
            s.transform.localPosition = Vector3.zero;
            Fire(s, clip, volume, pitch);
        }

        public void PlayAt(AudioClip clip, Vector3 position, float volume = 1f, float pitchJitter = 0f)
        {
            if (clip == null) return;
            AudioSource s = NextVoice();
            s.spatialBlend = 1f;
            s.transform.position = position;
            Fire(s, clip, volume, 1f + Random.Range(-pitchJitter, pitchJitter));
        }

        public void PlayRandomAt(AudioClip[] clips, Vector3 position, float volume = 1f, float pitchJitter = 0.08f)
        {
            if (clips == null || clips.Length == 0) return;
            PlayAt(clips[Random.Range(0, clips.Length)], position, volume, pitchJitter);
        }

        void Fire(AudioSource s, AudioClip clip, float volume, float pitch)
        {
            s.pitch = pitch;
            s.PlayOneShot(clip, Mathf.Clamp01(volume * sfxVolume * masterVolume));
        }

        AudioSource NextVoice()
        {
            for (int i = 0; i < m_pool.Count; i++)
            {
                AudioSource s = m_pool[(m_nextVoice + i) % m_pool.Count];
                if (!s.isPlaying)
                {
                    m_nextVoice = (m_nextVoice + i + 1) % m_pool.Count;
                    return s;
                }
            }
            AudioSource oldest = m_pool[m_nextVoice];
            m_nextVoice = (m_nextVoice + 1) % m_pool.Count;
            return oldest;
        }

        public AudioSource CreateLoop(
            AudioClip clip,
            Vector3 position,
            Transform parent,
            float volume = 1f,
            float minDistance = -1f,
            float maxDistance = -1f,
            float spatialBlend = 1f)
        {
            if (clip == null) return null;
            GameObject go = new GameObject("Loop " + clip.name);
            go.transform.SetParent(parent, true);
            go.transform.position = position;
            AudioSource s = go.AddComponent<AudioSource>();
            s.clip = clip;
            s.loop = true;
            s.playOnAwake = false;
            s.spatialBlend = Mathf.Clamp01(spatialBlend);
            s.rolloffMode = AudioRolloffMode.Linear;
            s.minDistance = minDistance > 0f ? minDistance : spatialMinDistance;
            s.maxDistance = maxDistance > s.minDistance ? maxDistance : spatialMaxDistance;
            s.dopplerLevel = 0f;
            s.volume = Mathf.Clamp01(volume * sfxVolume * masterVolume);
            return s;
        }

        void Update()
        {
            if (m_fade == null && m_currentMusic != null)
                m_currentMusic.volume = Mathf.MoveTowards(m_currentMusic.volume, MusicTarget, Time.unscaledDeltaTime);

            if (m_mouseDownLastFrame && GUIUtility.hotControl != 0)
                PlayUI(uiClick);
            m_mouseDownLastFrame = Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;

            CheckChat();

            if (Time.unscaledTime >= m_nextScan)
            {
                m_nextScan = Time.unscaledTime + 0.5f;
                EnsureListener();
                AttachPlayerAudio();
            }
        }

        void CheckChat()
        {
            LobbySession session = LobbySession.Instance;
            LobbyClient client = session != null ? session.Client : null;
            if (client == null)
            {
                m_lastChatCount = -1;
                return;
            }

            int count = client.Chat.Count;
            string last = count > 0 ? client.Chat[count - 1] : null;

            if (m_lastChatCount >= 0 && count > 0 &&
                (count != m_lastChatCount || !ReferenceEquals(last, m_lastChatLine)))
            {
                PlayUI(chatMessage);
            }

            m_lastChatCount = count;
            m_lastChatLine = last;
        }

        void EnsureListener()
        {
            AudioListener[] all = FindObjectsByType<AudioListener>(FindObjectsSortMode.None);
            AudioListener activeExternal = null;

            foreach (AudioListener l in all)
            {
                if (l != m_ownListener && l.isActiveAndEnabled)
                {
                    if (activeExternal == null)
                        activeExternal = l;
                    else
                        l.enabled = false;
                }
            }

            if (activeExternal != null)
            {
                if (m_ownListener != null) m_ownListener.enabled = false;
                return;
            }

            Camera cam = Camera.main;
            if (cam != null)
            {
                AudioListener camListener = cam.GetComponent<AudioListener>();
                if (camListener == null)
                    camListener = cam.gameObject.AddComponent<AudioListener>();
                camListener.enabled = true;
                if (m_ownListener != null) m_ownListener.enabled = false;
            }
            else if (SceneManager.GetActiveScene().name != LobbySession.GameScene)
            {
                if (m_ownListener == null) m_ownListener = gameObject.AddComponent<AudioListener>();
                m_ownListener.enabled = true;
            }
        }

        void AttachPlayerAudio()
        {
            NetPlayer[] players = FindObjectsByType<NetPlayer>(FindObjectsSortMode.None);
            foreach (NetPlayer p in players)
            {
                if (p.GetComponent<NetPlayerAudio>() == null)
                    p.gameObject.AddComponent<NetPlayerAudio>();
            }
        }
    }
}