using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Core.BarracksSystem;
using Core.InventorySystem;
using Core.TowerDefense;
using Core.Village;
using Core.VillageEvents;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Core.VerticalSlice
{
    /// <summary>
    /// Point de départ de la vertical slice « Nomin » (sauvegarde après la défense du jour 4, cf. GD3 Séquencier VS).
    /// Démarre tout seul dans SceneVerticalSlice (aucun objet à ajouter à la scène) et applique :
    ///  - tous les bâtiments du village au niveau 2 ;
    ///  - 3 héros niveau 2 : Arc long (tour d'archer), Esprit de pierre (autel), Chaman de glace (libre) ;
    ///  - 2 défenses déjà construites et actives ;
    ///  - un stock calibré sur les coûts réels du scénario, avec ~20 % de réserve.
    /// Pour le désactiver : VerticalSliceDay4Setup.Enabled = false avant le chargement de la scène.
    /// </summary>
    public sealed class VerticalSliceDay4Setup : MonoBehaviour
    {
        public const string SceneName = "SceneVerticalSlice";
        public static bool Enabled = true;

        // Emplacements (positions dans la scène) :
        //  DefenseSlot_03 (149,79)  : à portée du chemin A, côté convergence  -> tour principale (Arc long)
        //  DefenseSlot_04 (122,59)  : approche du village côté chemin B       -> autel (Esprit de pierre)
        //  DefenseSlot_05 (185,39)  : chemin B, reste libre pour la tour d'archer de la gestion 1
        //  DefenseSlot_01 / 02      : restent libres (tour de chaman, etc.)
        private const string MainTowerSlot = "DefenseSlot_03";
        private const string AltarSlot = "DefenseSlot_04";

        private const int StartingHeroLevel = 2;
        private const int StartingBuildingLevel = 2;

        // Coûts du scénario (valeurs réelles lues dans les assets) :
        //   recrutement Arbalète 20 Nourriture + 10 Bois ; tour d'archer / chaman 50 Bois + 20 Pierre ;
        //   améliorations de tour 10 puis 20 Bois.
        //   Gestion 1 : recrutement (10 Bois, 20 Nourriture) + tour d'archer (50 Bois, 20 Pierre) + amélioration (20 Bois)
        //   Gestion 2 : tour de chaman (50 Bois, 20 Pierre) + amélioration (20 Bois)
        // Le stock ci-dessous = besoin cumulé des deux gestions + 20 % de réserve (arrondi au supérieur).
        // À recalculer si les coûts des assets changent.
        private const int NeedBois = 10 + 50 + 20 + 50 + 20;
        private const int NeedPierre = 20 + 20;
        private const int NeedNourriture = 20;

        private static int Reserve(int need) => Mathf.CeilToInt(need * 1.2f);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoStart()
        {
            if (!Enabled || SceneManager.GetActiveScene().name != SceneName) return;
            if (FindFirstObjectByType<VerticalSliceDay4Setup>() != null) return;
            new GameObject("[VerticalSlice] Day4 Setup").AddComponent<VerticalSliceDay4Setup>();
        }

        private IEnumerator Start()
        {
            // Laisse tous les Start() de la scène s'exécuter (tours, bâtiments, caserne) avant de modifier l'état.
            yield return null;
            yield return null;

            var construction = FindFirstObjectByType<DefenseConstructionUI>();
            var village = FindFirstObjectByType<VillageManager>();
            var roster = FindFirstObjectByType<HeroRoster>();
            if (construction == null || village == null || roster == null || village.HdvInventory == null)
            {
                Debug.LogWarning("[VerticalSlice] Départ jour 4 annulé : DefenseConstructionUI / VillageManager / HeroRoster / stock HDV introuvable.");
                Destroy(gameObject);
                yield break;
            }

            // Enregistre un point de reprise à chaque lancement de vague (pour « Recommencer » après une défaite).
            if (FindFirstObjectByType<VerticalSliceCheckpointRecorder>() == null)
                new GameObject("[VerticalSlice] Checkpoint").AddComponent<VerticalSliceCheckpointRecorder>();
            if (FindFirstObjectByType<VerticalSliceWaveTimerHud>() == null)
                new GameObject("[VerticalSlice] Wave Timer").AddComponent<VerticalSliceWaveTimerHud>();
            if (FindFirstObjectByType<VerticalSliceEndScreen>() == null)
                new GameObject("[VerticalSlice] End Screen").AddComponent<VerticalSliceEndScreen>();

            // Défaite précédente : on reprend l'état d'avant la défense perdue au lieu de l'état du jour 4.
            if (VerticalSliceCheckpoint.TryTakeForRestore(out var snapshot))
            {
                yield return RestoreCheckpoint(snapshot, construction, village, roster);
                Destroy(gameObject);
                yield break;
            }

            RaiseVillageBuildings();

            var items = FindItems();
            var altarDef = FindDefinition(construction, requireBarracks: true);
            var towerDef = FindDefinition(construction, requireBarracks: false);
            var towerSlot = FindSlot(MainTowerSlot);
            var altarSlot = FindSlot(AltarSlot);
            if (altarDef == null || towerDef == null || towerSlot == null || altarSlot == null)
            {
                Debug.LogWarning("[VerticalSlice] Départ jour 4 : catalogue ou emplacements introuvables, défenses non posées.");
            }

            // 1) Stock temporaire = stock final + coût des 2 défenses (la construction débite le stock).
            ApplyStock(village.HdvInventory, items, extraBois: BuildCost(altarDef, items.bois) + BuildCost(towerDef, items.bois),
                extraPierre: BuildCost(altarDef, items.pierre) + BuildCost(towerDef, items.pierre));

            // 2) Héros de départ.
            var archer = roster.Recruit(ClasseHeros.ArcLong, StartingHeroLevel);
            var stone = roster.Recruit(ClasseHeros.Tank, StartingHeroLevel);
            var ice = roster.Recruit(ClasseHeros.ChamanGlace, StartingHeroLevel);
            if (archer == null || stone == null || ice == null)
                Debug.LogWarning("[VerticalSlice] Camp de recrutement trop petit pour les 3 héros de départ.");

            // 3) Défenses de départ.
            TowerHeroStation tower = null;
            Barracks altar = null;
            string why1 = null, why2 = null;
            if (towerDef != null && towerSlot != null && construction.TryBuild(towerSlot, towerDef, out why1))
                tower = towerSlot.Occupant != null ? towerSlot.Occupant.GetComponent<TowerHeroStation>() : null;
            else if (towerDef != null) Debug.LogWarning("[VerticalSlice] Tour non construite : " + why1);

            if (altarDef != null && altarSlot != null && construction.TryBuild(altarSlot, altarDef, out why2))
            {
                BarracksFlagPlacement.CancelActivePlacement(); // pose automatique de l'étendard
                altar = altarSlot.Occupant != null ? altarSlot.Occupant.GetComponent<Barracks>() : null;
            }
            else if (altarDef != null) Debug.LogWarning("[VerticalSlice] Autel non construit : " + why2);

            yield return null; // les Start() des nouvelles défenses

            // 4) Affectations.
            if (tower != null && archer != null && !tower.AssignHero(archer))
                Debug.LogWarning("[VerticalSlice] Affectation de l'Arc long à la tour refusée.");
            if (altar != null && stone != null && !altar.AssignHero(stone))
                Debug.LogWarning("[VerticalSlice] Affectation de l'Esprit de pierre à l'autel refusée.");

            // 5) Stock final calibré.
            ApplyStock(village.HdvInventory, items, 0, 0);

            Debug.Log($"[VerticalSlice] Départ jour 4 appliqué — héros {roster.Count}, stock Bois {Reserve(NeedBois)} / Pierre {Reserve(NeedPierre)} / Nourriture {Reserve(NeedNourriture)}.");
            // Référence du bilan final : état de départ de la démo (avant le convoi).
            VerticalSliceCheckpoint.Baseline = VerticalSliceCheckpoint.Build(0);

            // 6) Gestion 1, étape 2 : événement « convoi » (deux cargaisons au choix : bois ou pierre).
            //    L'asset VS_Convoi est dans le catalogue du VillageEventManager (jamais tiré au hasard : minNight 99).
            var events = FindFirstObjectByType<VillageEventManager>();
            var convoy = Resources.FindObjectsOfTypeAll<VillageEventDefinition>().FirstOrDefault(d => d.name == ConvoyEventName);
            if (events != null && convoy != null) events.Present(convoy);
            else Debug.LogWarning("[VerticalSlice] Événement convoi introuvable (VillageEventManager ou asset VS_Convoi absent du catalogue).");

            Destroy(gameObject);
        }

        private const string ConvoyEventName = "VS_Convoi";

        /// <summary>Ressources suivies par le point de reprise.</summary>
        internal static ItemDefinition[] StockItems()
        {
            var i = FindItems();
            return new[] { i.bois, i.pierre, i.nourriture, i.fer }.Where(x => x != null).ToArray();
        }

        // Rejoue la photo prise au lancement de la défense perdue.
        private IEnumerator RestoreCheckpoint(VerticalSliceCheckpoint.Snapshot snap, DefenseConstructionUI construction,
            VillageManager village, HeroRoster roster)
        {
            // 1) Niveaux des bâtiments du village (avant le recrutement : la capacité du camp en dépend).
            foreach (var b in FindObjectsByType<Building>(FindObjectsInactive.Exclude))
                if (snap.buildingLevels.TryGetValue(b.name, out int level) && b.CurrentLevel != level) b.SetLevel(level);

            var stockItems = StockItems();
            var defs = snap.defenses
                .Select(d => (data: d, def: construction.Catalog.FirstOrDefault(x => x != null && x.name == d.definition),
                              slot: FindSlot(d.slot)))
                .ToList();

            // 2) Stock temporaire = stock sauvegardé + coût des défenses reconstruites (la construction débite le stock).
            foreach (var item in stockItems)
            {
                int extra = defs.Where(x => x.def != null).Sum(x => BuildCost(x.def, item));
                Set(village.HdvInventory, item, (snap.stock.TryGetValue(item.name, out int v) ? v : 0) + extra);
            }

            // 3) Héros, dans le même ordre (les indices des défenses s'y réfèrent).
            var heroes = new List<heros>();
            foreach (var h in snap.heroes)
            {
                var hero = roster.Recruit(h.classe, h.level);
                if (hero != null)
                {
                    hero.Initialize(h.name, h.classe, h.level);
                    if (h.experience > 0) hero.AddExperience(h.experience);
                }
                heroes.Add(hero);
            }

            // 4) Défenses (niveau d'amélioration + héros affecté).
            var built = new List<(VerticalSliceCheckpoint.DefenseData data, GameObject go)>();
            foreach (var (data, def, slot) in defs)
            {
                string why = null;
                if (def == null || slot == null || !construction.TryBuild(slot, def, out why))
                {
                    Debug.LogWarning($"[VerticalSlice] Reprise : défense '{data.definition}' non reconstruite" + (def != null ? " : " + why : "."));
                    continue;
                }
                BarracksFlagPlacement.CancelActivePlacement();
                built.Add((data, slot.Occupant));
            }
            yield return null; // Start() des défenses

            foreach (var (data, go) in built)
            {
                if (go == null) continue;
                if (go.TryGetComponent<Building>(out var building) && building.CurrentLevel != data.level) building.SetLevel(data.level);
                heros hero = data.heroIndex >= 0 && data.heroIndex < heroes.Count ? heroes[data.heroIndex] : null;
                if (hero == null) continue;
                bool ok = go.TryGetComponent<TowerHeroStation>(out var tower) ? tower.AssignHero(hero)
                    : go.TryGetComponent<Barracks>(out var barracks) && barracks.AssignHero(hero);
                if (!ok) Debug.LogWarning($"[VerticalSlice] Reprise : affectation de {hero.HeroName} refusée.");
            }

            // 5) Expéditions en cours au lancement (restent annulables jusqu'au relancement de la vague).
            var exploration = FindFirstObjectByType<Core.Village.Exploration.ExplorationManager>();
            if (exploration != null)
                for (int i = 0; i < snap.heroes.Count; i++)
                {
                    string mission = snap.heroes[i].expeditionMission;
                    if (string.IsNullOrEmpty(mission) || heroes[i] == null) continue;
                    var def = exploration.AllMissions.FirstOrDefault(m => m != null && m.name == mission);
                    string reason = null;
                    if (def == null || !exploration.TryStartMission(def, heroes[i], out reason))
                        Debug.LogWarning($"[VerticalSlice] Reprise : expédition '{mission}' non relancée. {reason}");
                }

            // 6) Stock exact et prochaine vague = celle qu'on rejoue.
            foreach (var item in stockItems)
                Set(village.HdvInventory, item, snap.stock.TryGetValue(item.name, out int v) ? v : 0);
            var spawner = FindFirstObjectByType<Core.WaveSystem.WaveSpawner>();
            if (spawner != null) spawner.RestoreProgress(snap.waveNumber);

            Debug.Log($"[VerticalSlice] Reprise avant la vague {snap.waveNumber} appliquée.");
        }

        private static void RaiseVillageBuildings()
        {
            foreach (var building in FindObjectsByType<Building>(FindObjectsInactive.Exclude))
                if (building.Definition != null && building.Definition.MaxLevel >= StartingBuildingLevel &&
                    building.CurrentLevel < StartingBuildingLevel)
                    building.SetLevel(StartingBuildingLevel);
        }

        private struct Items { public ItemDefinition bois, pierre, nourriture, fer; }

        private static Items FindItems()
        {
            var all = Resources.FindObjectsOfTypeAll<ItemDefinition>();
            ItemDefinition Named(string n) => all.FirstOrDefault(i => i != null && string.Equals(i.name, n, System.StringComparison.OrdinalIgnoreCase));
            return new Items { bois = Named("Bois"), pierre = Named("Pierre"), nourriture = Named("Nourriture"), fer = Named("Fer") };
        }

        private static void ApplyStock(Inventory inv, Items items, int extraBois, int extraPierre)
        {
            Set(inv, items.bois, Reserve(NeedBois) + extraBois);
            Set(inv, items.pierre, Reserve(NeedPierre) + extraPierre);
            Set(inv, items.nourriture, Reserve(NeedNourriture));
            Set(inv, items.fer, 0);
        }

        private static void Set(Inventory inv, ItemDefinition item, int target)
        {
            if (item == null) return;
            int diff = target - inv.Count(item);
            if (diff > 0) inv.Add(item, diff);
            else if (diff < 0) inv.Remove(item, -diff);
        }

        private static int BuildCost(DefenseBuildingDefinition def, ItemDefinition item)
        {
            if (def == null || item == null || def.costs == null) return 0;
            return def.costs.Where(c => c.item == item).Sum(c => c.amount);
        }

        private static DefenseBuildingDefinition FindDefinition(DefenseConstructionUI construction, bool requireBarracks)
        {
            foreach (var def in construction.Catalog)
            {
                if (def == null || def.prefab == null) continue;
                bool isBarracks = def.prefab.GetComponent<Barracks>() != null;
                if (requireBarracks) { if (isBarracks) return def; continue; }
                if (!isBarracks && def.prefab.GetComponent<TowerHeroStation>() != null &&
                    def.displayName.ToLowerInvariant().Contains("archer")) return def;
            }
            return null;
        }

        private static DefenseBuildSlot FindSlot(string objectName)
            => FindObjectsByType<DefenseBuildSlot>(FindObjectsInactive.Include).FirstOrDefault(s => s.name == objectName);
    }
}
