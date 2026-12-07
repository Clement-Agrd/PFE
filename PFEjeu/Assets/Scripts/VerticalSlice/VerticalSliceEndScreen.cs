using System.Collections;
using System.Linq;
using System.Text;
using Core.BarracksSystem;
using Core.TowerDefense;
using Core.Village.Exploration;
using Core.WaveSystem;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using static Core.PauseMenu.PauseUiKit;

namespace Core.VerticalSlice
{
    /// <summary>
    /// Fin explicite de la vertical slice : après la victoire sur la dernière vague (jour 6), affiche le bilan
    /// (défenses terminées, héros recrutés, expédition, constructions et améliorations, état final du village)
    /// puis la fin de la démonstration. Aucune troisième gestion ne démarre.
    /// </summary>
    public sealed class VerticalSliceEndScreen : MonoBehaviour
    {
        private const string MainMenuScene = "MainMenu";

        private WaveSpawner _spawner;
        private GameObject _root;
        private TMP_Text _body;

        private void OnEnable()
        {
            _spawner = FindFirstObjectByType<WaveSpawner>();
            if (_spawner != null) _spawner.OnAllWavesCompleted += OnAllWavesCompleted;
        }

        private void OnDisable()
        {
            if (_spawner != null) _spawner.OnAllWavesCompleted -= OnAllWavesCompleted;
            GameFreeze.ReleasePause(this);
            GameFreeze.ReleaseCursorUnlock(this);
        }

        private void OnDestroy() { if (_root != null) Destroy(_root); }

        private void OnAllWavesCompleted() => StartCoroutine(ShowAfterDefenseReport());

        private IEnumerator ShowAfterDefenseReport()
        {
            // Le rapport de la dernière vague (butin, expérience, retour d'expédition) s'affiche une frame après la victoire :
            // on le laisse lire et fermer avant le bilan de la démonstration.
            yield return new WaitForSecondsRealtime(0.6f);
            var session = FindFirstObjectByType<VillageDefenseSession>();
            while (session != null && session.IsReportOpen) yield return null;
            Show();
        }

        private void Show()
        {
            if (_root == null) BuildUi();
            _body.text = BuildSummary();
            _body.GetComponentInParent<ScrollRect>().verticalNormalizedPosition = 1;
            _root.SetActive(true);
            GameFreeze.RequestPause(this);
            GameFreeze.RequestCursorUnlock(this);
        }

        private static string BuildSummary()
        {
            var sb = new StringBuilder();
            var start = VerticalSliceCheckpoint.Baseline;
            var end = VerticalSliceCheckpoint.Build(0);
            var roster = FindFirstObjectByType<HeroRoster>();
            var exploration = FindFirstObjectByType<ExplorationManager>();

            sb.AppendLine("<b>Défenses terminées</b>");
            sb.AppendLine("Jour 5 : remportée\nJour 6 : remportée\n");

            sb.AppendLine("<b>Héros</b>");
            if (roster != null)
            {
                foreach (var h in roster.Heroes.Where(h => h != null))
                {
                    string role = h.AssignedTower != null ? "tour" : h.AssignedBarracks != null ? "autel"
                        : h.IsOnExpedition ? "en expédition" : "libre";
                    bool isNew = start != null && !start.heroes.Any(s => s.name == h.HeroName);
                    sb.AppendLine($"{h.HeroName} · {h.ClasseName} niveau {h.Level} · {role}" + (isNew ? "  <color=#F2C75A>(recruté pendant la démo)</color>" : ""));
                }
                sb.AppendLine($"Total : {roster.Count} héros\n");
            }

            sb.AppendLine("<b>Expédition</b>");
            var results = exploration != null ? exploration.RecentResults : null;
            if (results == null || results.Count == 0) sb.AppendLine("Aucune expédition terminée.");
            else
                foreach (var r in results.Take(3))
                {
                    string loot = r.Loot.Count == 0 ? "aucun butin" : string.Join(", ", r.Loot.Select(l => $"+{l.amount} {l.item.DisplayName}"));
                    sb.AppendLine($"{r.HeroName} · {r.Mission.DisplayName} : {r.Status} · {loot} · {r.ExperienceSummary}");
                }
            sb.AppendLine();

            sb.AppendLine("<b>Constructions et améliorations</b>");
            int changes = 0;
            if (end != null && start != null)
            {
                foreach (var d in end.defenses)
                {
                    var before = start.defenses.FirstOrDefault(s => s.slot == d.slot);
                    if (before == null) { sb.AppendLine($"Construit : {d.display} ({d.slot}) niveau {d.level}"); changes++; }
                    else if (d.level > before.level) { sb.AppendLine($"Amélioré : {d.display} ({d.slot}) niveau {before.level} → {d.level}"); changes++; }
                }
                foreach (var pair in end.buildingLevels)
                    if (start.buildingLevels.TryGetValue(pair.Key, out int lv) && pair.Value > lv)
                    { sb.AppendLine($"Amélioré : {pair.Key} niveau {lv} → {pair.Value}"); changes++; }
            }
            if (changes == 0) sb.AppendLine("Aucun changement par rapport au départ.");
            sb.AppendLine();

            sb.AppendLine("<b>État final du village</b>");
            if (end != null)
            {
                foreach (var d in end.defenses)
                {
                    string hero = d.heroIndex >= 0 && d.heroIndex < end.heroes.Count ? end.heroes[d.heroIndex].name : "aucun héros";
                    sb.AppendLine($"{d.display} ({d.slot}) niveau {d.level} · {hero}");
                }
                sb.AppendLine("Stock : " + string.Join(" · ", end.stock.Select(p => $"{p.Value} {p.Key}")));
            }
            return sb.ToString();
        }

        private void BuildUi()
        {
            var canvasGo = new GameObject("VerticalSliceEndCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            SceneManager.MoveGameObjectToScene(canvasGo, gameObject.scene);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 700;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = .5f;
            _root = canvasGo;

            var dim = NewImage("Dim", canvasGo.transform, Dim);
            Stretch(dim.rectTransform); dim.raycastTarget = true;
            var card = NewImage("Card", dim.transform, Card, 20);
            Anchor(card.rectTransform, new Vector2(.5f, .5f), new Vector2(.5f, .5f), Vector2.zero, new Vector2(1240, 940));

            var title = NewText("Title", card.transform, "Bilan de la démonstration", 38, Accent, TextAlignmentOptions.Center, FontStyles.Bold);
            Anchor(title.rectTransform, new Vector2(.5f, 1), new Vector2(.5f, 1), new Vector2(0, -24), new Vector2(1120, 64));

            var scroll = NewRect("Scroll", card.transform);
            Stretch(scroll, 40); scroll.offsetMin = new Vector2(40, 190); scroll.offsetMax = new Vector2(-40, -100);
            var view = NewImage("Viewport", scroll, new Color(1, 1, 1, .01f));
            Stretch(view.rectTransform); view.raycastTarget = true; view.gameObject.AddComponent<Mask>().showMaskGraphic = false;
            _body = NewText("Text", view.transform, "", 25, TextMain, TextAlignmentOptions.TopLeft);
            var content = _body.rectTransform;
            content.anchorMin = new Vector2(0, 1); content.anchorMax = Vector2.one; content.pivot = new Vector2(.5f, 1); content.sizeDelta = Vector2.zero;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var sr = scroll.gameObject.AddComponent<ScrollRect>();
            sr.viewport = view.rectTransform; sr.content = content; sr.horizontal = false;
            sr.movementType = ScrollRect.MovementType.Clamped; sr.scrollSensitivity = 40;

            var end = NewText("End", card.transform, "Fin de la démonstration — merci d'avoir joué à Nomin.", 30, Accent, TextAlignmentOptions.Center, FontStyles.Bold);
            Anchor(end.rectTransform, new Vector2(.5f, 0), new Vector2(.5f, 0), new Vector2(0, 112), new Vector2(1120, 56));

            var menu = NewButton(card.transform, "Menu principal", ReturnToMenu, ButtonStyle.Primary, 28);
            Anchor((RectTransform)menu.transform, new Vector2(.5f, 0), new Vector2(.5f, 0), new Vector2(-270, 32), new Vector2(500, 64));
            var replay = NewButton(card.transform, "Rejouer la démo", Replay, ButtonStyle.Secondary, 28);
            Anchor((RectTransform)replay.transform, new Vector2(.5f, 0), new Vector2(.5f, 0), new Vector2(270, 32), new Vector2(500, 64));
            _root.SetActive(false);
        }

        private void ReturnToMenu()
        {
            Release();
            VerticalSliceCheckpoint.Reset();
            SceneManager.LoadScene(MainMenuScene);
        }

        private void Replay()
        {
            Release();
            VerticalSliceCheckpoint.Reset();
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(gameObject.scene.path,
                new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadSceneAsync(gameObject.scene.path);
#endif
        }

        private void Release()
        {
            Time.timeScale = 1f;
            GameFreeze.ReleasePause(this);
            GameFreeze.ReleaseCursorUnlock(this);
        }
    }
}
