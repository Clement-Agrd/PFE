using System;
using System.Collections;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

using Core.PoolingSystem;
using Core.TowerDefense;

namespace Core.WaveSystem
{
    /// <summary>
    /// Gestionnaire des vagues.
    ///
    /// Les différentes SpawnEntry sont lancées en parallèle
    /// et peuvent utiliser différentes SpawnZone.
    ///
    /// Chaque SpawnZone peut posséder sa propre spline.
    /// </summary>
    public sealed class WaveSpawner : MonoBehaviour
    {
        // ============================================================
        // REFERENCES
        // ============================================================

        [Header("Waves")]

        [SerializeField]
        private WaveSetDefinition waveSet;


        [Tooltip("Retour au village après chaque vague, y compris en boucle infinie.")]
        [SerializeField] private bool villageBetweenWaves;
        public bool IsDefeated { get; private set; }
        public event Action OnDefenseCompleted;

        [Header("Pooling")]

        [Tooltip(
            "Optionnel. Si assigné, les ennemis sont récupérés depuis le pool."
        )]
        [SerializeField]
        private PoolManager poolManager;


        [Header("Spawn Zones")]

        [Tooltip(
            "Toutes les zones utilisables par les SpawnEntry."
        )]
        [SerializeField]
        private List<SpawnZone> zones =
            new();

        [Header("Aperçu de spawn")]

        [Tooltip(
            "Délai minimum avant le premier spawn afin que " +
            "l'aperçu de la zone reste visible."
        )]
        [SerializeField, Min(0f)]
        private float minPreviewDuration = 2.5f;

        // ============================================================
        // RUNTIME
        // ============================================================

        private Dictionary<string, SpawnZone>
            _zonesById;


        /// <summary>Reprise : replace le spawner pour que la prochaine vague lancée soit le numéro donné (1 = première).</summary>
        public void RestoreProgress(int nextWaveNumber)
        {
            int count = waveSet != null ? waveSet.Waves.Count : 0;
            if (count == 0 || _isWaveActive) return;
            int n = Mathf.Max(0, nextWaveNumber - 1);
            _waveIndex = n % count;
            _loop = n / count;
        }

        private int _waveIndex;

        private int _loop;

        private int _aliveCount;

        private bool _isWaveActive;


        private bool _customWave;

        private const float RecoveryCheckInterval = 1f;
        private const float StrandedTimeout = 10f;
        private const float BuriedDepth = 1.25f;
        private readonly List<GameObject> _spawned = new();
        private readonly Dictionary<GameObject, float> _strandedSince = new();
        private float _nextRecoveryCheck;


        // ============================================================
        // PUBLIC
        // ============================================================

        public int Loop =>
            _loop;


        public int AliveCount =>
            _aliveCount;


        public bool IsWaveActive =>
            _isWaveActive;


        public bool HasMoreWaves =>
            waveSet != null &&
            waveSet.Waves.Count > 0 &&
            (
                waveSet.LoopEndless ||
                _waveIndex <
                waveSet.Waves.Count
            );


        public bool CanStartWave =>
            isActiveAndEnabled && !IsDefeated && !_isWaveActive &&
            HasMoreWaves;


        /// <summary>Vrai si une vague personnalisée peut démarrer (aucune en cours).</summary>
        public bool CanStartCustomWave =>
            isActiveAndEnabled && !IsDefeated && !_isWaveActive;


        public int NextWaveNumber =>
            waveSet != null
                ? _loop *
                  waveSet.Waves.Count +
                  _waveIndex +
                  1
                : 0;


        // ============================================================
        // EVENTS
        // ============================================================

        public event Action<int>
            OnWaveStarted;


        public event Action<int>
            OnWaveCompleted;


        public event Action
            OnAllWavesCompleted;


        /// <summary>
        /// Ennemi créé + zone depuis laquelle il vient.
        ///
        /// TowerDefenseLevel utilise cette information
        /// pour lui attribuer la bonne spline.
        /// </summary>
        public event Action<
            GameObject,
            SpawnZone
        > OnEnemySpawned;

        public event Action<
            string,
            GameObject,
            int
        > OnZoneSpawnStarted;

        public event Action<string>
            OnZoneSpawnFinished;

        // ============================================================
        // UNITY
        // ============================================================

        [HideInInspector] private float _stageCountdown = -1f;
        private int _stageIndex, _stageCount;

        /// <summary>Secondes restantes avant la prochaine salve de la vague en cours (&lt; 0 : aucun minuteur).</summary>
        public float StageCountdown => _stageCountdown;
        /// <summary>Numéro (1-based) de la salve qui va démarrer, et nombre total de salves de la vague.</summary>
        public int UpcomingStageNumber => _stageIndex + 1;
        public int StageCount => _stageCount;

        private void Awake()
        {
            BuildZoneLookup();
        }


        private void Update()
        {
            float now = Time.time;
            if (!_isWaveActive || _spawned.Count == 0 || Time.timeScale <= 0f || now < _nextRecoveryCheck)
                return;

            _nextRecoveryCheck = now + RecoveryCheckInterval;
            var terrains = Terrain.activeTerrains;
            for (int i = _spawned.Count - 1; i >= 0; i--)
            {
                var enemy = _spawned[i];
                if (enemy == null)
                {
                    _strandedSince.Remove(enemy);
                    _spawned.RemoveAt(i);
                    _aliveCount--;
                    continue;
                }

                if (!enemy.activeInHierarchy)
                {
                    if (enemy.TryGetComponent<IWaveEnemy>(out var inactive)) HandleDefeated(inactive);
                    continue;
                }

                // A stationary enemy fighting or waiting at the end of its route is still valid.
                if (!enemy.TryGetComponent<NavMeshAgent>(out var agent) ||
                    (agent.isOnNavMesh && !IsBuried(enemy.transform.position, terrains)))
                {
                    _strandedSince.Remove(enemy);
                    continue;
                }

                if (_strandedSince.TryAdd(enemy, now) || now - _strandedSince[enemy] < StrandedTimeout)
                    continue;

                if (enemy.TryGetComponent<EnemyController>(out var controller)) controller.Dismiss();
                else if (enemy.TryGetComponent<NavEnemy>(out var legacy)) legacy.Dismiss();
            }
        }

        private static bool IsBuried(Vector3 position, Terrain[] terrains)
        {
            foreach (var terrain in terrains)
            {
                Vector3 origin = terrain.transform.position;
                Vector3 size = terrain.terrainData.size;
                if (position.x < origin.x || position.x > origin.x + size.x ||
                    position.z < origin.z || position.z > origin.z + size.z)
                    continue;

                if (position.y < origin.y + terrain.SampleHeight(position) - BuriedDepth)
                    return true;
            }
            return false;
        }

        private void BuildZoneLookup()
        {
            _zonesById =
                new Dictionary<
                    string,
                    SpawnZone
                >();


            foreach (SpawnZone zone in zones)
            {
                if (zone == null)
                    continue;


                if (string.IsNullOrWhiteSpace(
                        zone.Id))
                {
                    Debug.LogWarning(
                        $"[WaveSpawner] " +
                        $"La zone {zone.name} n'a pas d'Id.",
                        zone
                    );

                    continue;
                }


                if (!_zonesById.TryAdd(
                        zone.Id,
                        zone))
                {
                    Debug.LogWarning(
                        $"[WaveSpawner] " +
                        $"Id de zone en double : '{zone.Id}'.",
                        zone
                    );
                }
            }
        }


        // ============================================================
        // WAVE
        // ============================================================

        /// <summary>
        /// À brancher sur le bouton "Vague suivante".
        /// </summary>
        public void StartNextWave()
        {
            if (!CanStartWave)
            {
                Debug.Log(
                    "[WaveSpawner] Impossible de lancer une vague."
                );

                return;
            }


            StartCoroutine(
                RunWave()
            );
        }


        /// <summary>
        /// Lance une vague composée à la volée (banc de test des tours),
        /// sans passer par le WaveSet. Retourne false si une vague est en cours.
        /// </summary>
        public bool StartCustomWave(
            IReadOnlyList<SpawnEntry> entries)
        {
            if (!CanStartCustomWave ||
                entries == null ||
                entries.Count == 0)
            {
                return false;
            }


            StartCoroutine(
                RunCustomWave(entries)
            );

            return true;
        }


        /// <summary>
        /// Stoppe la vague en cours et retire tous les ennemis encore vivants.
        /// </summary>
        public void FailDefense()
        {
            if (IsDefeated) return;
            IsDefeated = true;
            DismissAll();
        }
        public void DismissAll()
        {
            StopAllCoroutines();
            _stageCountdown = -1f;

            List<GameObject> alive =
                new List<GameObject>(_spawned);

            foreach (GameObject enemy in alive)
            {
                if (enemy == null ||
                    !enemy.activeInHierarchy)
                {
                    continue;
                }

                if (enemy.TryGetComponent(
                        out EnemyController controller))
                {
                    controller.Dismiss();
                }
                else if (enemy.TryGetComponent<NavEnemy>(out var legacy))
                {
                    legacy.Dismiss();
                }
            }

            _spawned.Clear();
            _strandedSince.Clear();
            _nextRecoveryCheck = 0f;

            _aliveCount = 0;
            _isWaveActive = false;
            _customWave = false;
        }


        private IEnumerator RunCustomWave(
            IReadOnlyList<SpawnEntry> entries)
        {
            _isWaveActive = true;
            _customWave = true;

            OnWaveStarted?.Invoke(0);

            List<Coroutine> running =
                new List<Coroutine>();

            foreach (SpawnEntry entry in entries)
            {
                running.Add(
                    StartCoroutine(
                        RunEntry(entry)
                    )
                );
            }

            foreach (Coroutine coroutine in running)
            {
                yield return coroutine;
            }

            while (_aliveCount > 0)
            {
                yield return null;
            }

            OnWaveCompleted?.Invoke(0);

            _isWaveActive = false;
            _customWave = false;
        }


        private IEnumerator RunWave()
        {
            _isWaveActive =
                true;


            WaveDefinition wave =
                waveSet.Waves[
                    _waveIndex
                ];


            int globalNumber =
                NextWaveNumber;


            OnWaveStarted?.Invoke(
                globalNumber
            );


            if (wave.StartDelay > 0f)
            {
                yield return new WaitForSeconds(
                    wave.StartDelay
                );
            }


            // Les lignes d'une même salve (stage) fonctionnent simultanément. La salve suivante démarre quand tous
            // les ennemis de la précédente sont battus, après un minuteur (StageCountdown) visible à l'écran.
            var stages = wave.Spawns.Select(s => Mathf.Max(0, s.stage)).Distinct().OrderBy(x => x).ToList();
            _stageCount = stages.Count;
            for (int si = 0; si < stages.Count; si++)
            {
                _stageIndex = si;
                if (si > 0)
                {
                    while (_aliveCount > 0) yield return null;
                    float left = wave.StageCountdown;
                    while (left > 0f)
                    {
                        _stageCountdown = left;
                        left -= Time.deltaTime; // temps mis à l'échelle : gelé en pause
                        yield return null;
                    }
                    _stageCountdown = -1f;
                }
                List<Coroutine> running = new List<Coroutine>();
                foreach (SpawnEntry entry in wave.Spawns)
                    if (Mathf.Max(0, entry.stage) == stages[si]) running.Add(StartCoroutine(RunEntry(entry)));
                foreach (Coroutine coroutine in running) yield return coroutine;
            }
            _stageCountdown = -1f;


            // Attend que tous les ennemis soient :
            // - morts (les ennemis affectés à une herse continuent à la combattre).
            while (_aliveCount > 0)
            {
                yield return null;
            }


            OnWaveCompleted?.Invoke(
                globalNumber
            );


            _waveIndex++;


            if (_waveIndex >=
                waveSet.Waves.Count)
            {
                if (waveSet.LoopEndless)
                {
                    _waveIndex = 0;

                    _loop++;
                }
                else
                {
                    _isWaveActive =
                        false;


                    OnAllWavesCompleted?.Invoke();
                    OnDefenseCompleted?.Invoke();


                    yield break;
                }
            }


            _isWaveActive = false;
            if (villageBetweenWaves) OnDefenseCompleted?.Invoke();
        }


        // ============================================================
        // SPAWN ENTRY
        // ============================================================

        private IEnumerator RunEntry(
            SpawnEntry entry)
        {
            if (entry.prefab == null)
                yield break;


            // Pas de montée en difficulté pour une vague personnalisée.
            float scale =
                _customWave || waveSet == null
                    ? 1f
                    : 1f +
                      _loop *
                      waveSet.CountScalePerLoop;


            int totalCount =
                Mathf.Max(
                    1,
                    Mathf.RoundToInt(
                        entry.count *
                        scale
                    )
                );


            // Affiche l'aperçu AVANT le spawn.
            OnZoneSpawnStarted?.Invoke(
                entry.zoneId,
                entry.prefab,
                totalCount
            );


            float delay =
                Mathf.Max(
                    entry.startDelay,
                    minPreviewDuration
                );


            if (delay > 0f)
            {
                yield return new WaitForSeconds(
                    delay
                );
            }


            SpawnZone zone =
                ResolveZone(
                    entry.zoneId
                );


            int spawned = 0;

            while (spawned <
                   totalCount)
            {
                int thisBurst =
                    Mathf.Min(
                        entry.burstSize,
                        totalCount -
                        spawned
                    );


                for (int i = 0;
                     i < thisBurst;
                     i++)
                {
                    SpawnOne(
                        entry.prefab,
                        zone
                    );
                }


                spawned +=
                    thisBurst;


                if (spawned <
                    totalCount &&
                    entry.burstInterval > 0f)
                {
                    yield return
                        new WaitForSeconds(
                            entry.burstInterval
                        );
                }
            }


            OnZoneSpawnFinished?.Invoke(
                entry.zoneId
            );
        }


        // ============================================================
        // ZONES
        // ============================================================

        private SpawnZone ResolveZone(
            string zoneId)
        {
            if (!string.IsNullOrEmpty(
                    zoneId) &&
                _zonesById.TryGetValue(
                    zoneId,
                    out SpawnZone zone))
            {
                return zone;
            }


            Debug.LogWarning(
                $"[WaveSpawner] Zone '{zoneId}' introuvable. " +
                $"L'ennemi apparaîtra à la position du WaveSpawner."
            );


            return null;
        }


        // ============================================================
        // SPAWN
        // ============================================================

        private void SpawnOne(
            GameObject prefab,
            SpawnZone zone)
        {
            Vector3 position;

            if (zone != null)
            {
                if (!zone.TryGetRandomPoint(
                        out position))
                {
                    Debug.LogError(
                        $"[WaveSpawner] Spawn annulé pour {prefab.name} : " +
                        $"aucun NavMesh valide dans la zone '{zone.name}'.",
                        zone
                    );

                    return;
                }
            }
            else
            {
                if (!NavMesh.SamplePosition(
                        transform.position,
                        out NavMeshHit fallbackHit,
                        5f,
                        NavMesh.AllAreas))
                {
                    Debug.LogError(
                        $"[WaveSpawner] Spawn annulé pour {prefab.name} : " +
                        "aucun NavMesh valide près du WaveSpawner.",
                        this
                    );

                    return;
                }

                position =
                    fallbackHit.position;
            }


            GameObject instance =
                poolManager != null
                    ? poolManager.Spawn(
                        prefab,
                        position,
                        Quaternion.identity
                    )
                    : Instantiate(
                        prefab,
                        position,
                        Quaternion.identity
                    );


            if (instance == null)
                return;


            if (!instance.TryGetComponent(
                    out IWaveEnemy enemy))
            {
                Debug.LogWarning(
                    $"[WaveSpawner] {instance.name} " +
                    $"n'implémente pas IWaveEnemy.",
                    instance
                );

                return;
            }


            // Important :
            // on compte et on écoute AVANT l'initialisation.
            //
            // Comme ça, si l'ennemi est immédiatement
            // retiré pour une raison quelconque,
            // le compteur reste correct.
            _spawned.Add(
                instance
            );


            _aliveCount++;


            enemy.Defeated +=
                HandleDefeated;


            OnEnemySpawned?.Invoke(
                instance,
                zone
            );
        }


        // ============================================================
        // DEFEAT
        // ============================================================

        private void HandleDefeated(
            IWaveEnemy enemy)
        {
            if (enemy == null) return;
            enemy.Defeated -= HandleDefeated;
            if (enemy is not Component component || !_spawned.Remove(component.gameObject)) return;

            _strandedSince.Remove(component.gameObject);
            _aliveCount--;
        }
    }
}