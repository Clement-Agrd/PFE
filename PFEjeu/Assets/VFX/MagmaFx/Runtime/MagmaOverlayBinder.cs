using System;
using System.Collections.Generic;
using UnityEngine;

namespace MagmaFx
{
    /// <summary>Comment le matériau de magma est posé sur le modèle.</summary>
    public enum MagmaOverlayMode
    {
        AppendMaterial = 0,     // matériau ajouté à la fin du renderer : le moins cher, pour un modèle à UN seul sous-mesh
        ChildRenderer = 1       // renderer enfant qui redessine le mesh : fonctionne avec plusieurs sous-meshes (coût de skinning doublé)
    }

    /// <summary>Valeurs envoyées au shader (par MaterialPropertyBlock, un par emplacement de matériau).</summary>
    public struct MagmaOverlayValues
    {
        public float heat;
        public float flare;
        public float keyHue, hueRange, satMin, valMin, soft;
        public float maskMode;
        public Texture maskTexture;
        public bool debugMask;
    }

    /// <summary>
    /// Pose le matériau de magma sur un ou plusieurs renderers et lui fournit la texture d'origine (pour trouver les zones à enflammer).
    /// Ne modifie jamais les matériaux d'origine : Detach() remet tout comme avant.
    /// </summary>
    internal sealed class MagmaOverlayBinder
    {
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int BaseMapStId = Shader.PropertyToID("_BaseMap_ST");
        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        private static readonly int MaskMapId = Shader.PropertyToID("_MaskMap");
        private static readonly int MaskModeId = Shader.PropertyToID("_MaskMode");
        private static readonly int KeyHueId = Shader.PropertyToID("_KeyHue");
        private static readonly int HueRangeId = Shader.PropertyToID("_HueRange");
        private static readonly int SatMinId = Shader.PropertyToID("_SatMin");
        private static readonly int ValMinId = Shader.PropertyToID("_ValMin");
        private static readonly int SoftId = Shader.PropertyToID("_Soft");
        private static readonly int HeatId = Shader.PropertyToID("_Heat");
        private static readonly int FlareId = Shader.PropertyToID("_Flare");
        private static readonly int DebugMaskId = Shader.PropertyToID("_DebugMask");

        private sealed class Entry
        {
            public Renderer drawn;                 // renderer qui porte les matériaux de magma
            public Renderer source;                // renderer d'origine
            public Material[] originalMaterials;   // à restaurer (mode Append)
            public GameObject createdObject;       // à détruire (mode Child)
            public int[] slots;                    // emplacements de matériau de magma sur 'drawn'
            public Texture[] textures;             // texture d'origine pour chaque emplacement
            public Vector4[] tilings;
        }

        private readonly List<Entry> entries = new List<Entry>();
        private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();

        public bool IsAttached => entries.Count > 0;

        public void Attach(Renderer[] targets, Material overlay, MagmaOverlayMode mode, int sourceMaterialIndex)
        {
            Detach();
            if (overlay == null || targets == null) return;

            for (int i = 0; i < targets.Length; i++)
            {
                Renderer target = targets[i];
                if (target == null) continue;
                Entry entry = mode == MagmaOverlayMode.AppendMaterial
                    ? AttachAppend(target, overlay, sourceMaterialIndex)
                    : AttachChild(target, overlay);
                if (entry != null) entries.Add(entry);
            }
        }

        public void Apply(in MagmaOverlayValues v)
        {
            for (int e = 0; e < entries.Count; e++)
            {
                Entry entry = entries[e];
                if (entry.drawn == null) continue;
                for (int s = 0; s < entry.slots.Length; s++)
                {
                    block.Clear();
                    block.SetTexture(BaseMapId, entry.textures[s] != null ? entry.textures[s] : Texture2D.whiteTexture);
                    block.SetVector(BaseMapStId, entry.tilings[s]);
                    block.SetFloat(HeatId, v.heat);
                    block.SetFloat(FlareId, v.flare);
                    block.SetFloat(KeyHueId, v.keyHue);
                    block.SetFloat(HueRangeId, v.hueRange);
                    block.SetFloat(SatMinId, v.satMin);
                    block.SetFloat(ValMinId, v.valMin);
                    block.SetFloat(SoftId, v.soft);
                    block.SetFloat(MaskModeId, v.maskMode);
                    block.SetFloat(DebugMaskId, v.debugMask ? 1f : 0f);
                    if (v.maskTexture != null) block.SetTexture(MaskMapId, v.maskTexture);
                    entry.drawn.SetPropertyBlock(block, entry.slots[s]);
                }
            }
        }

        public void SetEnabled(bool enabled)
        {
            for (int e = 0; e < entries.Count; e++)
                if (entries[e].createdObject != null) entries[e].createdObject.SetActive(enabled);
        }

        /// <summary>Remet les matériaux d'origine et détruit les renderers créés.</summary>
        public void Detach()
        {
            for (int e = 0; e < entries.Count; e++)
            {
                Entry entry = entries[e];
                if (entry.createdObject != null) UnityEngine.Object.Destroy(entry.createdObject);
                else if (entry.drawn != null && entry.originalMaterials != null) entry.drawn.sharedMaterials = entry.originalMaterials;
            }
            entries.Clear();
        }

        #region Modes
        private static Entry AttachAppend(Renderer target, Material overlay, int sourceMaterialIndex)
        {
            Material[] original = target.sharedMaterials;
            var extended = new Material[original.Length + 1];
            Array.Copy(original, extended, original.Length);
            extended[original.Length] = overlay;
            target.sharedMaterials = extended;

            Material source = original.Length > 0 ? original[Mathf.Clamp(sourceMaterialIndex, 0, original.Length - 1)] : null;
            return new Entry
            {
                drawn = target,
                source = target,
                originalMaterials = original,
                slots = new[] { original.Length },
                textures = new[] { ReadTexture(source, out Vector4 st) },
                tilings = new[] { st }
            };
        }

        private static Entry AttachChild(Renderer target, Material overlay)
        {
            Material[] original = target.sharedMaterials;
            var overlays = new Material[original.Length];
            var slots = new int[original.Length];
            var textures = new Texture[original.Length];
            var tilings = new Vector4[original.Length];
            for (int i = 0; i < original.Length; i++)
            {
                overlays[i] = overlay;
                slots[i] = i;
                textures[i] = ReadTexture(original[i], out tilings[i]);
            }

            var go = new GameObject("MagmaOverlay") { layer = target.gameObject.layer };
            Renderer drawn;
            var skinned = target as SkinnedMeshRenderer;
            if (skinned != null)
            {
                go.transform.SetParent(target.transform.parent, false);
                go.transform.localPosition = target.transform.localPosition;
                go.transform.localRotation = target.transform.localRotation;
                go.transform.localScale = target.transform.localScale;
                var copy = go.AddComponent<SkinnedMeshRenderer>();
                copy.sharedMesh = skinned.sharedMesh;
                copy.bones = skinned.bones;                           // même squelette : le magma suit l'animation
                copy.rootBone = skinned.rootBone;
                copy.localBounds = skinned.localBounds;
                copy.updateWhenOffscreen = skinned.updateWhenOffscreen;
                copy.quality = skinned.quality;
                drawn = copy;
            }
            else
            {
                var filter = target.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) { UnityEngine.Object.Destroy(go); return null; }
                go.transform.SetParent(target.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                drawn = go.AddComponent<MeshRenderer>();
            }
            drawn.sharedMaterials = overlays;
            drawn.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            drawn.receiveShadows = false;

            return new Entry { drawn = drawn, source = target, createdObject = go, slots = slots, textures = textures, tilings = tilings };
        }
        #endregion

        private static Texture ReadTexture(Material material, out Vector4 tiling)
        {
            tiling = new Vector4(1f, 1f, 0f, 0f);
            if (material == null) return null;

            int id = material.HasProperty(BaseMapId) ? BaseMapId : material.HasProperty(MainTexId) ? MainTexId : 0;
            if (id == 0) return null;

            Vector2 scale = material.GetTextureScale(id);       // tuile / décalage de la texture d'origine
            Vector2 offset = material.GetTextureOffset(id);
            tiling = new Vector4(scale.x, scale.y, offset.x, offset.y);
            return material.GetTexture(id);
        }
    }
}
