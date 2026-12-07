using Core.WaveSystem;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using static Core.PauseMenu.PauseUiKit;

namespace Core.VerticalSlice
{
    /// <summary>Affiche « Salve suivante (n/total) dans m:ss » pendant la vague, une fois la salve précédente battue.</summary>
    public sealed class VerticalSliceWaveTimerHud : MonoBehaviour
    {
        private WaveSpawner _spawner;
        private GameObject _root;
        private TMP_Text _text;
        private int _lastSeconds = -1;

        private void Start()
        {
            _spawner = FindFirstObjectByType<WaveSpawner>();
            var canvasGo = new GameObject("VerticalSliceWaveTimerCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            SceneManager.MoveGameObjectToScene(canvasGo, gameObject.scene);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 640;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = .5f;
            _root = canvasGo;

            var bg = NewImage("Timer", canvasGo.transform, Card, 14);
            Anchor(bg.rectTransform, new Vector2(.5f, 1), new Vector2(.5f, 1), new Vector2(0, -86), new Vector2(620, 50));
            _text = NewText("Label", bg.transform, "", 24, Accent, TextAlignmentOptions.Center, FontStyles.Bold);
            Stretch(_text.rectTransform, 6);
            _root.SetActive(false);
        }

        private void OnDestroy() { if (_root != null) Destroy(_root); }

        private void Update()
        {
            if (_spawner == null || _root == null) return;
            float left = _spawner.StageCountdown;
            bool show = left >= 0f && _spawner.IsWaveActive;
            if (_root.activeSelf != show) _root.SetActive(show);
            if (!show) return;
            int seconds = Mathf.CeilToInt(left);
            if (seconds == _lastSeconds) return;
            _lastSeconds = seconds;
            _text.text = $"Salve {_spawner.UpcomingStageNumber}/{_spawner.StageCount} dans {seconds / 60}:{seconds % 60:00}";
            _text.color = seconds <= 5 ? Danger : Accent;
        }
    }
}
