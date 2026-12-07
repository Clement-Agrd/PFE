using UnityEngine;
using UnityEngine.Rendering;

namespace MagmaFx
{
    /// <summary>Les 2 couches de particules de la flamme du crâne.</summary>
    public enum MagmaParticleKind
    {
        Flame,      // petites langues de feu
        Embers      // braises qui s'envolent
    }

    /// <summary>
    /// Réglage des ParticleSystem par le code (utilisé par l'installateur et par MagmaFxController).
    /// Tout est exprimé pour une échelle de 1 ; Apply() recalcule tailles, vitesses et débit pour une autre échelle.
    /// </summary>
    public static class MagmaParticleSetup
    {
        #region Constantes (échelle 1)
        private const float FlameRate = 26f;               // langues / s
        private const float EmberRate = 4f;                // braises / s
        private const float FlameSizeMin = 0.22f, FlameSizeMax = 0.34f;
        private const float EmberSizeMin = 0.02f, EmberSizeMax = 0.04f;
        private const float FlameRise = 0.35f, FlameRiseMax = 0.70f;
        private const float EmberRise = 0.40f, EmberRiseMax = 0.90f;
        private const float SourceRadius = 0.05f;          // zone d'où naît la flamme
        private const float MaxScale = 4f;                 // dimensionne maxParticles
        #endregion

        #region Configuration (une fois)
        public static void Configure(ParticleSystem system, MagmaParticleKind kind)
        {
            system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);   // les modules ne se règlent pas pendant la lecture
            bool isFlame = kind == MagmaParticleKind.Flame;

            ParticleSystem.MainModule main = system.main;
            main.loop = true;
            main.playOnAwake = false;
            main.prewarm = false;
            main.duration = 2f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;      // la flamme traîne légèrement derrière l'ennemi qui bouge
            main.scalingMode = ParticleSystemScalingMode.Local;
            main.startSpeed = 0f;
            main.startColor = Color.white;                                   // la couleur vient du dégradé sur la vie
            main.startLifetime = isFlame ? new ParticleSystem.MinMaxCurve(0.45f, 0.80f) : new ParticleSystem.MinMaxCurve(0.8f, 1.4f);
            main.maxParticles = Mathf.CeilToInt((isFlame ? FlameRate : EmberRate) * MaxScale * 1.4f * 1.3f);

            ParticleSystem.EmissionModule emission = system.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;                                      // fixé par Apply()

            ParticleSystem.ShapeModule shape = system.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radiusThickness = 1f;
            shape.rotation = Vector3.zero;

            // Les 3 axes DOIVENT partager le même mode (TwoConstants), sinon Unity lève une erreur.
            ParticleSystem.VelocityOverLifetimeModule velocity = system.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.World;            // monte toujours à la verticale, même si l'ennemi penche
            velocity.x = new ParticleSystem.MinMaxCurve(0f, 0f);
            velocity.z = new ParticleSystem.MinMaxCurve(0f, 0f);
            velocity.y = new ParticleSystem.MinMaxCurve(0f, 0f);             // fixé par Apply()

            ParticleSystem.NoiseModule noise = system.noise;
            noise.enabled = true;
            noise.frequency = isFlame ? 0.8f : 0.5f;
            noise.quality = ParticleSystemNoiseQuality.Low;
            noise.strength = 0.15f;                                          // mis à l'échelle par Apply()

            ParticleSystem.ColorOverLifetimeModule color = system.colorOverLifetime;
            color.enabled = true;
            color.color = new ParticleSystem.MinMaxGradient(BuildGradient(isFlame));

            ParticleSystem.SizeOverLifetimeModule size = system.sizeOverLifetime;
            size.enabled = isFlame;                                          // la langue grossit vite puis se resserre en s'élevant
            if (isFlame)
            {
                var curve = new AnimationCurve(new Keyframe(0f, 0.5f), new Keyframe(0.25f, 1f), new Keyframe(1f, 0.1f));
                size.size = new ParticleSystem.MinMaxCurve(1f, curve);
            }

            var particleRenderer = system.GetComponent<ParticleSystemRenderer>();
            particleRenderer.renderMode = ParticleSystemRenderMode.Billboard;   // reste debout à l'écran : la goutte pointe vers le haut
            particleRenderer.shadowCastingMode = ShadowCastingMode.Off;
            particleRenderer.receiveShadows = false;
        }

        private static Gradient BuildGradient(bool isFlame)
        {
            var gradient = new Gradient();
            if (isFlame)
            {
                gradient.SetKeys(
                    new[]
                    {
                        new GradientColorKey(new Color(1.0f, 0.80f, 0.30f), 0f),     // coeur jaune doré
                        new GradientColorKey(new Color(1.0f, 0.45f, 0.08f), 0.45f),  // orange
                        new GradientColorKey(new Color(0.55f, 0.07f, 0.02f), 1f)     // rouge sombre
                    },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.12f), new GradientAlphaKey(0.8f, 0.6f), new GradientAlphaKey(0f, 1f) });
            }
            else
            {
                gradient.SetKeys(
                    new[] { new GradientColorKey(new Color(1f, 0.7f, 0.25f), 0f), new GradientColorKey(new Color(0.8f, 0.15f, 0.03f), 1f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0f, 1f) });
            }
            return gradient;
        }
        #endregion

        #region Exécution
        /// <summary>Applique l'échelle de la flamme et son intensité (amount : 0 = éteinte, 1 = pleine).</summary>
        public static void Apply(ParticleSystem system, MagmaParticleKind kind, float scale, float amount)
        {
            bool isFlame = kind == MagmaParticleKind.Flame;
            scale = Mathf.Clamp(scale, 0.1f, MaxScale);

            ParticleSystem.MainModule main = system.main;
            main.startSize = isFlame
                ? new ParticleSystem.MinMaxCurve(FlameSizeMin * scale, FlameSizeMax * scale)
                : new ParticleSystem.MinMaxCurve(EmberSizeMin * scale, EmberSizeMax * scale);

            ParticleSystem.ShapeModule shape = system.shape;
            shape.radius = SourceRadius * scale;

            ParticleSystem.VelocityOverLifetimeModule velocity = system.velocityOverLifetime;
            velocity.y = isFlame
                ? new ParticleSystem.MinMaxCurve(FlameRise * scale, FlameRiseMax * scale)
                : new ParticleSystem.MinMaxCurve(EmberRise * scale, EmberRiseMax * scale);

            ParticleSystem.NoiseModule noise = system.noise;
            noise.strength = 0.15f * scale;

            ParticleSystem.EmissionModule emission = system.emission;
            emission.rateOverTime = (isFlame ? FlameRate : EmberRate) * scale * Mathf.Max(0f, amount);
        }
        #endregion
    }
}
