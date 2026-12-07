using System;
using Core.HealthSystem;
using Core.PoolingSystem;
using Core.StatsSystem;
using StatType = Core.StatsSystem.EnumStats.StatTypes;
using UnityEngine;

/// <summary>
/// Une tour de défense : détecte les ennemis dans sa portée (via une SOTower)
/// et tire des projectiles à intervalle régulier. Gère aussi ses niveaux
/// (modèle 3D différent selon le niveau, avec un point de tir "FirePoint"
/// retrouvé dynamiquement sur le modèle instancié).
/// </summary>
public class Tower : MonoBehaviour
{
    [Header("Data")]
    // La fiche de données de cette tour (portée, cadence de tir, dégâts, modèles par niveau...).
    // Voir SOTower.cs pour le détail des champs.
    [SerializeField] private SOTower towerData;
    private SOTower specialization;
    public SOTower TowerData => specialization != null ? specialization : towerData;
    public int CurrentLevel => currentLevel;
    public SOTower BaseProfile => towerData;
    public Transform ModelAnchor => modelParent != null ? modelParent : transform;
    private int heroLevel;
    public float DetectionRange => TowerData != null ? TowerData.GetRange(heroLevel) : 0f;
    
    // Donné du héro qui va modifier la tour
    [SerializeField] private SoHero heroData;

    [Header("Level")]
    // Le niveau actuel de la tour. Initialisé à towerData.MinLevel au démarrage.
    [SerializeField] private int currentLevel;

    [Header("Model")]
    // Le parent sous lequel le modèle 3D du niveau actuel est instancié.
    [SerializeField] private Transform modelParent;
    // Le modèle actuellement affiché (détruit et remplacé à chaque changement de niveau).
    private GameObject currentModel;

    [Header("Projectile")]
    // Le point d'origine des tirs. Retrouvé automatiquement dans le modèle du
    // niveau courant (doit être un enfant nommé exactement "FirePoint").
    [SerializeField] private Transform firePoint;
    public Transform FirePoint => firePoint;

    // Le gestionnaire de pooling. INDISPENSABLE pour que les projectiles soient
    // recyclés au lieu d'être détruits/recréés à chaque tir (perf). Si ce champ
    // est vide, la tour utilise Instantiate() en secours (fonctionne, mais sans
    // le bénéfice du pooling).
    [SerializeField] private PoolManager poolManager;

    // Tout les system de la tour
    [Header("System")]
    [SerializeField] private IATower iaTower;
    public IATower IATower => iaTower;
    
    [SerializeField] private TowerShoot towerShoot;
    
    // Temps écoulé depuis le dernier tir.
    private float shootTimer;

    // Minuteur interne : la détection ne tourne pas à chaque frame mais toutes
    // les 0.1s, pour économiser les appels Physics.OverlapSphere (coûteux).
    private float timer;

    // Les layers physiques considérés comme des ennemis détectables.
    [SerializeField] private LayerMask enemyLayer;
    
    private EntityStats stats;

    //--------Détection--------//

    private void Update()
    {
        if (TowerData == null || stats == null || towerShoot == null || iaTower == null || !HasTarget()) return;

        // Le compteur de cadence avance par pas de 0.1s (le rythme de ce bloc),
        // pas par Time.deltaTime : cohérent avec la fréquence de détection ci-dessus.
        shootTimer += Time.deltaTime;

        
        float attackSpeed = stats.GetStat(StatType.AttackSpeed);

        if (attackSpeed > 0f && shootTimer >= 1f / attackSpeed)
        {
            towerShoot.Shoot();
            shootTimer = 0f;
        }
    }

    //--------Niveau--------//

    public void Awake()
    {
        if (towerData == null) return;

        // Démarre toujours au niveau minimum défini dans la fiche de données.
        currentLevel = towerData.MinLevel;
        stats = GetComponent<EntityStats>();
        if (iaTower == null) iaTower = GetComponent<IATower>();
        if (towerShoot == null) towerShoot = GetComponent<TowerShoot>();
        towerData.ApplyStatsTo(stats, currentLevel);
        UpdateModel();
    }

    /// <summary>
    /// Applique les bonus de Forge d'un piège/tour amélioré (niveau d'amélioration de l'objet
    /// posé). Remplace les bonus précédents de cette tour. À appeler au placement, avec
    /// ItemStack.UpgradeLevel de l'objet consommé.
    /// </summary>
    public void ApplyForgeUpgrade(Core.Village.ForgeDefinition forge, int itemLevel)
    {
        EntityStats stats = GetComponent<EntityStats>();
        if (stats == null || forge == null) return;

        stats.RemoveModifiersFromSource(this);
        Core.Village.ForgeCategoryRules rules = forge.GetRules(Core.InventorySystem.ItemCategory.Trap);
        if (rules == null || rules.bonuses == null || itemLevel <= 0) return;

        foreach (Core.Village.UpgradeBonus bonus in rules.bonuses)
            stats.AddModifier(bonus.stat, bonus.valuePerLevel * itemLevel, bonus.modifierType, this);
    }

    /// <summary>Fait monter la tour d'un niveau (borné entre MinLevel et MaxLevel), et met à jour son modèle.</summary>
    public void LevelUp() => SetLevel(currentLevel + 1);

    public void SetSpecialization(SOTower profile, int level = 0)
    {
        if (specialization == profile && heroLevel == level) return;
        bool profileChanged = specialization != profile;
        heroLevel = profile != null ? level : 0;
        specialization = profile;
        shootTimer = 0f;
        if (iaTower != null) iaTower.ClearTargets();
        ApplyProfile(profileChanged);
    }

    public void SetLevel(int level)
    {
        if (TowerData == null) return;
        int newLevel = Mathf.Clamp(
            level,
            TowerData.MinLevel,
            TowerData.MaxLevel
        );

        if (newLevel == currentLevel)
            return;

        currentLevel = newLevel;

        ApplyProfile();
    }

    private void ApplyProfile(bool updateModel = true)
    {
        if (TowerData == null || stats == null) return;
        TowerData.ApplyStatsTo(stats, Mathf.Clamp(currentLevel, TowerData.MinLevel, TowerData.MaxLevel), heroLevel);
        if (updateModel) UpdateModel();
    }

    /// <summary>
    /// Remplace le modèle 3D affiché par celui correspondant au niveau actuel
    /// (towerData.models[currentLevel - 1]), et retrouve le FirePoint dessus.
    /// </summary>
    private void UpdateModel()
    {
        var models = TowerData.models;
        if (models == null || models.Length == 0) return;

        // Les niveaux sont 1-indexés (niveau 1, 2, 3...) mais le tableau est
        // 0-indexé : d'où le -1.
        int modelIndex = Mathf.Clamp(currentLevel, TowerData.MinLevel, TowerData.MaxLevel) - 1;
        if (modelIndex < 0 || modelIndex >= models.Length) return;

        GameObject model = models[modelIndex];
        if (model == null) return;
        if (modelParent == null) return;

        // Détruit l'ancien modèle avant d'instancier le nouveau (évite les doublons).
        if (currentModel != null)
        {
            currentModel.SetActive(false);
            Destroy(currentModel);
        }

        currentModel = Instantiate(model, modelParent);
        currentModel.transform.localPosition = Vector3.zero;

        // Le point de tir DOIT être un enfant du modèle nommé exactement "FirePoint",
        // sinon les tirs échoueront silencieusement (firePoint restera null).
        firePoint = currentModel.transform.Find("FirePoint");
        FitModelCollider();
    }
    
    // Keep the physical body aligned with the visible model after each upgrade.
    private void FitModelCollider()
    {
        var body = GetComponent<BoxCollider>();
        if (body == null || body.isTrigger || currentModel == null) return;
        float bottom = float.PositiveInfinity, top = float.NegativeInfinity;
        foreach (var renderer in currentModel.GetComponentsInChildren<MeshRenderer>())
        {
            var bounds = renderer.bounds;
            bottom = Mathf.Min(bottom, transform.InverseTransformPoint(new Vector3(bounds.center.x, bounds.min.y, bounds.center.z)).y);
            top = Mathf.Max(top, transform.InverseTransformPoint(new Vector3(bounds.center.x, bounds.max.y, bounds.center.z)).y);
        }
        if (float.IsInfinity(bottom) || top - bottom < .001f) return;
        var size = body.size; size.y = top - bottom; body.size = size;
        var center = body.center; center.y = (top + bottom) * .5f; body.center = center;
    }
    // Dessine la portée de détection dans l'éditeur (visible quand la tour est sélectionnée).
    private void OnDrawGizmosSelected()
    {
        if (towerData == null) return;
        Gizmos.DrawWireSphere(transform.position, DetectionRange);
    }
    
    private bool HasTarget()
    {
        if (TowerData.TargetPriority == EnumTargetPriority.TargetPriority.All)
            return iaTower.AllTargets.Count > 0;
        return iaTower.CurrentTarget != null;
    }
}
