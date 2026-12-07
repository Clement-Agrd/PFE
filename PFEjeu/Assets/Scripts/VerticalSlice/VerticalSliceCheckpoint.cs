using System.Collections.Generic;
using System.Linq;
using Core.BarracksSystem;
using Core.InventorySystem;
using Core.TowerDefense;
using Core.Village;
using Core.Village.Exploration;
using Core.WaveSystem;
using UnityEngine;

namespace Core.VerticalSlice
{
    /// <summary>
    /// Point de reprise de la vertical slice : une photo de l'état du village prise au LANCEMENT de chaque défense
    /// (donc après la préparation du joueur). En cas de défaite, « Recommencer » recharge la scène et
    /// <see cref="VerticalSliceDay4Setup"/> rejoue cette photo au lieu de l'état par défaut du jour 4.
    /// La photo vit en mémoire statique : elle survit au rechargement de scène mais pas à la fermeture du jeu.
    /// </summary>
    public static class VerticalSliceCheckpoint
    {
        public sealed class HeroData
        {
            public string name; public ClasseHeros classe; public int level, experience;
            public string expeditionMission; // null = pas en expédition
        }

        public sealed class DefenseData
        {
            public string slot, definition, display; public int level;
            public int heroIndex = -1; // index dans Heroes, -1 = aucun
        }

        public sealed class Snapshot
        {
            public int waveNumber;
            public readonly Dictionary<string, int> buildingLevels = new();
            public readonly Dictionary<string, int> stock = new();
            public readonly List<HeroData> heroes = new();
            public readonly List<DefenseData> defenses = new();
        }

        public static Snapshot Current { get; private set; }

        /// <summary>Posé à la défaite : le prochain chargement de la scène reprend le point de reprise.</summary>
        public static bool RestoreOnNextLoad { get; set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { Current = null; Baseline = null; RestoreOnNextLoad = false; }

        /// <summary>Repart de zéro (nouvelle partie / rejouer la démo).</summary>
        public static void Reset() { Current = null; Baseline = null; RestoreOnNextLoad = false; }

        public static bool TryTakeForRestore(out Snapshot snapshot)
        {
            snapshot = Current;
            bool restore = RestoreOnNextLoad && snapshot != null;
            RestoreOnNextLoad = false;
            return restore;
        }

        /// <summary>État de départ du village (début de la démo) : sert de référence au bilan final.</summary>
        public static Snapshot Baseline { get; set; }

        public static void Capture(int waveNumber)
        {
            var snap = Build(waveNumber);
            if (snap == null) return;
            Current = snap;
            Debug.Log($"[VerticalSlice] Point de reprise enregistré avant la vague {waveNumber} " +
                      $"({snap.heroes.Count} héros, {snap.defenses.Count} défenses).");
        }

        public static Snapshot Build(int waveNumber)
        {
            var village = Object.FindFirstObjectByType<VillageManager>();
            var roster = Object.FindFirstObjectByType<HeroRoster>();
            var exploration = Object.FindFirstObjectByType<ExplorationManager>();
            var construction = Object.FindFirstObjectByType<DefenseConstructionUI>();
            if (village == null || roster == null || village.HdvInventory == null) return null;

            var snap = new Snapshot { waveNumber = waveNumber };

            foreach (var b in Object.FindObjectsByType<Building>(FindObjectsInactive.Exclude))
                if (b.GetComponent<TowerHeroStation>() == null && b.GetComponent<Barracks>() == null)
                    snap.buildingLevels[b.name] = b.CurrentLevel;

            foreach (var item in VerticalSliceDay4Setup.StockItems())
                snap.stock[item.name] = village.HdvInventory.Count(item);

            var missions = exploration != null ? exploration.GetActiveMissions().ToList() : null;
            foreach (var h in roster.Heroes)
            {
                if (h == null) continue;
                var data = new HeroData { name = h.HeroName, classe = h.Classe, level = h.Level, experience = h.Experience };
                var m = missions != null ? missions.FirstOrDefault(x => x.hero == h) : default;
                if (m.hero != null) data.expeditionMission = m.mission.name;
                snap.heroes.Add(data);
            }

            if (construction != null)
                foreach (var slot in Object.FindObjectsByType<DefenseBuildSlot>(FindObjectsInactive.Include))
                {
                    if (!slot.IsOccupied || !slot.Occupant.TryGetComponent<Building>(out var building)) continue;
                    var def = construction.Catalog.FirstOrDefault(d => d != null && slot.Occupant.name.StartsWith(d.displayName));
                    if (def == null) continue;
                    heros hero = slot.Occupant.TryGetComponent<TowerHeroStation>(out var tower) ? tower.AssignedHero
                        : slot.Occupant.TryGetComponent<Barracks>(out var barracks) ? barracks.AssignedHero : null;
                    snap.defenses.Add(new DefenseData
                    {
                        slot = slot.name, definition = def.name, display = def.displayName, level = building.CurrentLevel,
                        heroIndex = hero != null ? roster.Heroes.ToList().IndexOf(hero) : -1
                    });
                }

            return snap;
        }
    }

    /// <summary>Surveille la défense : photo au lancement de chaque vague, drapeau de reprise à la défaite.</summary>
    public sealed class VerticalSliceCheckpointRecorder : MonoBehaviour
    {
        private WaveSpawner _spawner;
        private bool _defeatFlagged;

        private void OnEnable()
        {
            _spawner = FindFirstObjectByType<WaveSpawner>();
            if (_spawner != null) _spawner.OnWaveStarted += OnWaveStarted;
        }

        private void OnDisable()
        {
            if (_spawner != null) _spawner.OnWaveStarted -= OnWaveStarted;
        }

        // OnWaveStarted part dès le lancement : le village est dans l'état préparé par le joueur.
        private void OnWaveStarted(int wave) => VerticalSliceCheckpoint.Capture(wave);

        private void Update()
        {
            if (_defeatFlagged || _spawner == null || !_spawner.IsDefeated) return;
            _defeatFlagged = true;
            VerticalSliceCheckpoint.RestoreOnNextLoad = true; // « Recommencer » reprendra avant la défense perdue
        }
    }
}
