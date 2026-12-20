using Unity.Entities;
using UnityEngine;
using UnityEngine.Rendering;

namespace CrowdCity
{
    public class CrowdFightFxBridge : MonoBehaviour
    {
        private ParticleSystem _dustPs;
        private ParticleSystem _sparkPs;
        private Material _particleMat;
        private Texture2D _softCircleTex;

        private World _cachedWorld;
        private EntityQuery _fxQuery;

        private void Awake()
        {
            _softCircleTex = CreateSoftCircleTexture(64);
            Shader particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (particleShader == null)
            {
                particleShader = Shader.Find("Particles/Standard Unlit");
            }
            if (particleShader == null)
            {
                particleShader = Shader.Find("Sprites/Default");
            }

            _particleMat = new Material(particleShader);
            if (_particleMat.HasProperty("_BaseMap")) _particleMat.SetTexture("_BaseMap", _softCircleTex);
            if (_particleMat.HasProperty("_MainTex")) _particleMat.SetTexture("_MainTex", _softCircleTex);
            if (_particleMat.HasProperty("_Surface")) _particleMat.SetFloat("_Surface", 1f);
            if (_particleMat.HasProperty("_Blend")) _particleMat.SetFloat("_Blend", 0f);
            _particleMat.enableInstancing = true;

            _dustPs = CreatePooledSystem("BrawlDustPS", isSpark: false);
            _sparkPs = CreatePooledSystem("BrawlSparkPS", isSpark: true);
        }

        private void OnDestroy()
        {
            if (_particleMat != null) Destroy(_particleMat);
            if (_softCircleTex != null) Destroy(_softCircleTex);
        }

        private ParticleSystem CreatePooledSystem(string goName, bool isSpark)
        {
            var go = new GameObject(goName);
            go.transform.SetParent(transform, false);

            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = isSpark ? 512 : 256;
            main.startLifetime = isSpark
                ? new ParticleSystem.MinMaxCurve(0.20f, 0.34f)
                : new ParticleSystem.MinMaxCurve(0.35f, 0.52f);
            main.startSpeed = isSpark
                ? new ParticleSystem.MinMaxCurve(2.6f, 5.4f)
                : new ParticleSystem.MinMaxCurve(1.1f, 2.5f);
            main.startSize = isSpark
                ? new ParticleSystem.MinMaxCurve(0.16f, 0.32f)
                : new ParticleSystem.MinMaxCurve(0.60f, 1.15f);
            main.gravityModifier = isSpark ? 0.35f : -0.22f;

            var emission = ps.emission;
            emission.enabled = false;

            var shape = ps.shape;
            shape.enabled = false;

            var sizeOverLife = ps.sizeOverLifetime;
            sizeOverLife.enabled = true;
            AnimationCurve sizeCurve = isSpark
                ? new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.1f))
                : new AnimationCurve(new Keyframe(0f, 0.55f), new Keyframe(0.3f, 1.15f), new Keyframe(1f, 0.25f));
            sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, sizeCurve);

            var psr = go.GetComponent<ParticleSystemRenderer>();
            psr.sharedMaterial = _particleMat;
            psr.shadowCastingMode = ShadowCastingMode.Off;
            psr.receiveShadows = false;

            ps.Play();
            return ps;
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
                _fxQuery = world.EntityManager.CreateEntityQuery(ComponentType.ReadWrite<FightFxEvent>());
            }

            if (_fxQuery.IsEmptyIgnoreFilter)
            {
                return;
            }

            Entity singleton = _fxQuery.GetSingletonEntity();
            var buffer = world.EntityManager.GetBuffer<FightFxEvent>(singleton);
            if (buffer.Length == 0)
            {
                return;
            }

            for (int i = 0; i < buffer.Length; i++)
            {
                var ev = buffer[i];
                EmitBrawlBurst(ev);
            }

            buffer.Clear();
        }

        private void EmitBrawlBurst(in FightFxEvent ev)
        {
            Vector3 center = new Vector3(ev.Position.x, 0.92f, ev.Position.y);

            // 3 swirling comic dust puffs
            for (int d = 0; d < 3; d++)
            {
                Vector3 jitter = Random.insideUnitSphere * 0.35f;
                jitter.y = Mathf.Abs(jitter.y) * 0.45f;
                Vector3 vel = new Vector3(Random.Range(-1.4f, 1.4f), Random.Range(0.7f, 1.6f), Random.Range(-1.4f, 1.4f));
                _dustPs.Emit(new ParticleSystem.EmitParams
                {
                    position = center + jitter,
                    velocity = vel,
                    startSize = Random.Range(0.62f, 1.08f),
                    startLifetime = Random.Range(0.35f, 0.50f),
                    startColor = new Color32(238, 236, 230, 185)
                }, 1);
            }

            // 5 bright comic impact sparks (flash yellow/white + both club colors)
            Color colA = new Color(ev.ColorA.x, ev.ColorA.y, ev.ColorA.z, 1f);
            Color colB = new Color(ev.ColorB.x, ev.ColorB.y, ev.ColorB.z, 1f);
            Color colFlash = new Color(1f, 0.86f, 0.24f, 1f);

            for (int s = 0; s < 5; s++)
            {
                Color c = s == 0 ? colFlash : (s % 2 == 1 ? colA : colB);
                Vector3 dir = new Vector3(Random.Range(-1f, 1f), Random.Range(0.35f, 1.15f), Random.Range(-1f, 1f)).normalized;
                _sparkPs.Emit(new ParticleSystem.EmitParams
                {
                    position = center + dir * 0.15f,
                    velocity = dir * Random.Range(2.8f, 5.2f),
                    startSize = Random.Range(0.18f, 0.32f),
                    startLifetime = Random.Range(0.20f, 0.32f),
                    startColor = c
                }, 1);
            }
        }

        private static Texture2D CreateSoftCircleTexture(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Color32[] px = new Color32[size * size];
            float half = (size - 1) * 0.5f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - r);
                    a = a * a;
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            }

            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }
    }
}
