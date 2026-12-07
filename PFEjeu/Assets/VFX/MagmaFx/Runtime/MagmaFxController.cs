using UnityEngine;

namespace MagmaFx
{
    /// <summary>Comment les zones à enflammer sont repérées sur le modèle.</summary>
    public enum MagmaMaskMode
    {
        ColorKey = 0,       // par la couleur de la texture d'origine (ex. l'orange de la bouche) : aucune retouche du modèle
        MaskTexture = 1     // par une texture de masque dédiée (canal R, mêmes UV que la texture d'origine)
    }

    /// <summary>
    /// Magma + petite flamme sur un ennemi.
    ///
    /// Ennemi (ce script)
    /// ├── Modèle (SkinnedMeshRenderer / MeshRenderer)  : reçoit le matériau de magma EN PLUS du sien
    /// └── MagmaFlame (ParticleSystem + MagmaEmbers)     : flamme du crâne (déplace cet objet pour la placer)
    ///
    /// API : Ignite / Extinguish / SetHeat (fondu), Flare (éclat bref : à appeler quand l'ennemi encaisse un coup), SetFlameScale, ResetFx.
    /// Le script s'éteint tout seul quand rien ne bouge : coût nul au repos (le magma s'anime dans le shader).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MagmaFxController : MonoBehaviour
    {
        #region Réglages
        [Header("Modèle")]
        [SerializeField] private Renderer[] targets;
        [SerializeField] private MagmaOverlayMode overlayMode = MagmaOverlayMode.AppendMaterial;
        [SerializeField, Min(0)] private int sourceMaterialIndex;      // matériau d'origine qui contient les zones orange
        [SerializeField] private Material overlayMaterial;             // M_MagmaOverlay (rempli par l'installateur)

        [Header("Zones à enflammer")]
        [SerializeField] private MagmaMaskMode maskMode = MagmaMaskMode.ColorKey;
        [SerializeField, ColorUsage(false)] private Color keyColor = new Color(0.75f, 0.38f, 0.12f);   // l'orange de la texture
        [SerializeField, Range(0.005f, 0.5f)] private float hueTolerance = 0.07f;
        [SerializeField, Range(0f, 1f)] private float minSaturation = 0.30f;
        [SerializeField, Range(0f, 1f)] private float minBrightness = 0.12f;
        [SerializeField, Range(0.005f, 0.3f)] private float softness = 0.06f;
        [SerializeField] private Texture maskTexture;
        [SerializeField] private bool showMask;                         // debug : affiche le masque en blanc

        [Header("Magma")]
        [SerializeField, Range(0f, 1f)] private float heat = 1f;
        [SerializeField, Min(0.05f)] private float fadeDuration = 0.6f;
        [SerializeField, Min(0.1f)] private float flareDecayPerSecond = 3f;
        [SerializeField] private bool igniteOnStart = true;

        [Header("Flamme du crâne")]
        [SerializeField] private ParticleSystem flame;
        [SerializeField] private ParticleSystem embers;
        [SerializeField, Min(0.1f)] private float flameScale = 1f;
        [SerializeField] private bool flameEnabled = true;
        #endregion

        #region État
        private MagmaOverlayBinder binder;      // créé dans Awake : il crée un MaterialPropertyBlock, interdit dans un initialiseur de champ de MonoBehaviour
        private float currentHeat;
        private float targetHeat;
        private float flare;
        private bool bound;
        private bool sleeping;          // true quand le script s'est lui-même mis en veille (enabled = false) : OnEnable / OnDisable ne doivent alors rien réinitialiser
        #endregion

        #region API publique
        public float Heat => targetHeat;
        public bool IsLit => targetHeat > 0f;

        /// <summary>Allume le magma et la flamme (fondu).</summary>
        public void Ignite() => SetHeat(1f);

        /// <summary>Éteint le magma et la flamme (fondu).</summary>
        public void Extinguish() => SetHeat(0f);

        /// <summary>Chaleur cible 0..1 (fondu, ou immédiat si instant).</summary>
        public void SetHeat(float value, bool instant = false)
        {
            targetHeat = Mathf.Clamp01(value);
            if (instant) currentHeat = targetHeat;
            Wake();
        }

        /// <summary>Éclat bref du magma (ex. quand l'ennemi encaisse un coup).</summary>
        public void Flare()
        {
            flare = 1f;
            Wake();
        }

        public void SetFlameScale(float value)
        {
            flameScale = Mathf.Max(0.1f, value);
            Wake();
        }

        public void SetFlameEnabled(bool value)
        {
            flameEnabled = value;
            Wake();
        }

        /// <summary>Remet l'état de départ (utile avec un pool d'ennemis).</summary>
        public void ResetFx()
        {
            flare = 0f;
            targetHeat = igniteOnStart ? heat : 0f;
            currentHeat = targetHeat;
            Wake();
        }
        #endregion

        #region Cycle de vie Unity
        private void Reset()
        {
            targets = PickMainRenderer();
        }

        private void Awake()
        {
            binder = new MagmaOverlayBinder();
            Bind();
        }

        private void OnEnable()
        {
            if (sleeping)
            {
                sleeping = false;       // simple réveil après une veille : on garde l'état courant
                return;
            }
            Bind();
            binder.SetEnabled(true);
            ResetFx();
        }

        private void OnDisable()
        {
            if (sleeping) return;       // veille volontaire : la flamme et le magma restent affichés
            binder.SetEnabled(false);
            StopFlame(flame);
            StopFlame(embers);
        }

        private void OnDestroy()
        {
            binder?.Detach();
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            currentHeat = Mathf.MoveTowards(currentHeat, targetHeat, dt / fadeDuration);
            flare = Mathf.MoveTowards(flare, 0f, dt * flareDecayPerSecond);
            ApplyDynamic();

            if (Mathf.Approximately(currentHeat, targetHeat) && flare <= 0f)
            {
                sleeping = true;
                enabled = false;
            }
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (!Application.isPlaying || !bound) return;
            ApplyDynamic();       // réglages modifiés dans l'Inspector pendant le Play : effet immédiat
        }
#endif
        #endregion

        #region Application
        private void Bind()
        {
            if (bound) return;
            if (overlayMaterial == null)
            {
                Debug.LogWarning("[MagmaFx] Aucun matériau de magma assigné : lance Tools > Magma FX > 1 Installer puis assigne M_MagmaOverlay.", this);
                return;
            }
            if (targets == null || targets.Length == 0) targets = PickMainRenderer();
            if (targets == null || targets.Length == 0)
            {
                Debug.LogWarning("[MagmaFx] Aucun renderer trouvé sur cet ennemi.", this);
                return;
            }

            WarnIfMultiSubMesh();
            binder.Attach(targets, overlayMaterial, overlayMode, sourceMaterialIndex);
            bound = binder.IsAttached;
        }

        private void Wake()
        {
            if (!gameObject.activeInHierarchy) return;      // (et non isActiveAndEnabled : le script est justement désactivé quand il dort)
            enabled = true;
            ApplyDynamic();
        }

        private void ApplyDynamic()
        {
            if (bound)
            {
                Color.RGBToHSV(keyColor, out float hue, out _, out _);
                binder.Apply(new MagmaOverlayValues
                {
                    heat = currentHeat,
                    flare = flare,
                    keyHue = hue,
                    hueRange = hueTolerance,
                    satMin = minSaturation,
                    valMin = minBrightness,
                    soft = softness,
                    maskMode = maskMode == MagmaMaskMode.MaskTexture ? 1f : 0f,
                    maskTexture = maskTexture,
                    debugMask = showMask
                });
            }

            float amount = flameEnabled ? currentHeat : 0f;
            DriveFlame(flame, MagmaParticleKind.Flame, amount);
            DriveFlame(embers, MagmaParticleKind.Embers, amount);
        }

        private void DriveFlame(ParticleSystem system, MagmaParticleKind kind, float amount)
        {
            if (system == null) return;
            MagmaParticleSetup.Apply(system, kind, flameScale, amount);
            if (amount > 0.001f)
            {
                if (!system.isPlaying) system.Play();
            }
            else if (system.isPlaying)
            {
                system.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }
        }

        private static void StopFlame(ParticleSystem system)
        {
            if (system != null && system.isPlaying) system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        #endregion

        #region Détection
        /// <summary>Le renderer le plus grand (le corps) parmi les MeshRenderer / SkinnedMeshRenderer enfants.</summary>
        private Renderer[] PickMainRenderer()
        {
            Renderer best = null;
            float bestSize = -1f;
            foreach (Renderer candidate in GetComponentsInChildren<Renderer>(true))
            {
                if (!(candidate is SkinnedMeshRenderer) && !(candidate is MeshRenderer)) continue;
                float size = candidate.bounds.size.sqrMagnitude;
                if (size > bestSize) { bestSize = size; best = candidate; }
            }
            return best != null ? new[] { best } : new Renderer[0];
        }

        private void WarnIfMultiSubMesh()
        {
            if (overlayMode != MagmaOverlayMode.AppendMaterial) return;
            foreach (Renderer target in targets)
            {
                if (target == null) continue;
                Mesh mesh = target is SkinnedMeshRenderer s ? s.sharedMesh : target.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh != null && mesh.subMeshCount > 1)
                {
                    Debug.LogWarning("[MagmaFx] '" + target.name + "' a " + mesh.subMeshCount + " sous-meshes : en mode AppendMaterial le magma ne s'affiche que sur le dernier. " +
                                     "Passe 'Overlay Mode' sur ChildRenderer.", this);
                    return;
                }
            }
        }
        #endregion
    }
}
