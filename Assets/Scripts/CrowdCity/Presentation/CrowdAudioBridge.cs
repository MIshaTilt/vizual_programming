using System.Collections.Generic;
using Unity.Entities;
using UnityEngine;

namespace CrowdCity
{
    public class CrowdAudioBridge : MonoBehaviour
    {
        [Header("SFX Clips")]
        public AudioClip RecruitClip;
        public AudioClip StealClip;
        public AudioClip EliminatedClip;
        public AudioClip CountdownClip;
        public AudioClip VictoryClip;
        public AudioClip DefeatClip;
        public AudioClip AmbienceClip;
        public AudioClip FightClip;

        [Header("Settings")]
        public int PoolSize = 12;
        [Range(0f, 1f)] public float SfxVolume = 0.6f;
        [Range(0f, 1f)] public float AmbienceVolume = 0.14f;

        private readonly List<AudioSource> _pool = new List<AudioSource>();
        private AudioSource _ambienceSource;
        private int _nextPoolIdx;
        private float _lastRecruitTime;
        private float _lastStealTime;
        private float _lastFightTime;
        private float _recruitComboPitch = 1f;

        private World _cachedWorld;
        private EntityQuery _soundQuery;

        private void Awake()
        {
            for (int i = 0; i < PoolSize; i++)
            {
                var go = new GameObject($"SFX_Voice_{i}");
                go.transform.SetParent(transform);
                var src = go.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.spatialBlend = 0f;
                _pool.Add(src);
            }

            if (AmbienceClip != null)
            {
                var ambGo = new GameObject("Ambience_Source");
                ambGo.transform.SetParent(transform);
                _ambienceSource = ambGo.AddComponent<AudioSource>();
                _ambienceSource.clip = AmbienceClip;
                _ambienceSource.loop = true;
                _ambienceSource.volume = AmbienceVolume;
                _ambienceSource.spatialBlend = 0f;
                _ambienceSource.Play();
            }
        }

        private void Start()
        {
            if (_ambienceSource == null && AmbienceClip != null)
            {
                var ambGo = new GameObject("Ambience_Source");
                ambGo.transform.SetParent(transform);
                _ambienceSource = ambGo.AddComponent<AudioSource>();
                _ambienceSource.clip = AmbienceClip;
                _ambienceSource.loop = true;
                _ambienceSource.volume = AmbienceVolume;
                _ambienceSource.spatialBlend = 0f;
                _ambienceSource.Play();
            }
        }

        private void Update()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated)
            {
                return;
            }

            if (_cachedWorld != world)
            {
                _cachedWorld = world;
                _soundQuery = world.EntityManager.CreateEntityQuery(ComponentType.ReadWrite<SoundEventElement>());
            }

            if (_soundQuery.IsEmptyIgnoreFilter)
            {
                return;
            }

            Entity singleton = _soundQuery.GetSingletonEntity();
            var buffer = world.EntityManager.GetBuffer<SoundEventElement>(singleton);
            if (buffer.Length == 0)
            {
                return;
            }

            float now = Time.unscaledTime;
            for (int i = 0; i < buffer.Length; i++)
            {
                var ev = buffer[i];
                switch (ev.Type)
                {
                    case CrowdConstants.SoundRecruitNeutral:
                        if (now - _lastRecruitTime >= 0.06f && RecruitClip != null)
                        {
                            _recruitComboPitch = (now - _lastRecruitTime < 0.45f)
                                ? Mathf.Min(1.45f, _recruitComboPitch + 0.04f)
                                : 1.0f;
                            _lastRecruitTime = now;
                            PlayClip(RecruitClip, SfxVolume * 0.65f, _recruitComboPitch);
                        }
                        break;

                    case CrowdConstants.SoundStealEnemy:
                        if (now - _lastStealTime >= 0.09f && StealClip != null)
                        {
                            _lastStealTime = now;
                            PlayClip(StealClip, SfxVolume * 0.8f, Random.Range(0.96f, 1.08f));
                        }
                        break;

                    case CrowdConstants.SoundTeamEliminated:
                        PlayClip(EliminatedClip, SfxVolume * 0.9f, 1.0f);
                        break;

                    case CrowdConstants.SoundCountdownTick:
                        PlayClip(CountdownClip, SfxVolume * 0.7f, 1.0f);
                        break;

                    case CrowdConstants.SoundVictory:
                        PlayClip(VictoryClip, SfxVolume, 1.0f);
                        break;

                    case CrowdConstants.SoundDefeat:
                        PlayClip(DefeatClip, SfxVolume, 1.0f);
                        break;

                    case CrowdConstants.SoundFight:
                        if (now - _lastFightTime >= 0.08f && FightClip != null)
                        {
                            _lastFightTime = now;
                            PlayClip(FightClip, SfxVolume * 0.78f, Random.Range(0.88f, 1.15f));
                        }
                        break;
                }
            }

            buffer.Clear();
        }

        private void PlayClip(AudioClip clip, float volume, float pitch)
        {
            if (clip == null || _pool.Count == 0)
            {
                return;
            }

            var src = _pool[_nextPoolIdx];
            _nextPoolIdx = (_nextPoolIdx + 1) % _pool.Count;
            src.pitch = pitch;
            src.volume = volume;
            src.PlayOneShot(clip);
        }
    }
}
