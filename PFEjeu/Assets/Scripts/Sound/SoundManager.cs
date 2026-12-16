using System.Collections.Generic;
using UnityEngine;
using Ami.BroAudio;
using UnityEngine.SceneManagement;

public class SoundManager : MonoBehaviour
{
    [SerializeField] private List<Music> musics;
    [SerializeField] private List<UI> ui;

    public static SoundManager Instance { get; private set; }
    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        Debug.Log("SoundManager Instance initialisée");
    }

    void Start()
    {
        string nameScene = SceneManager.GetActiveScene().name;

        if (nameScene == "MainMenu")
        {
            PlayMusic("MainMenu");
        }

        if (nameScene == "SceneVerticalSlice")
        {
            PlayMusic("VillageTheme");
        }
    }

    //----- Création de liste de son -----//
    [System.Serializable]
    public class Music
    {
        public string musicName;
        public SoundID musicSound;
    }

    [System.Serializable]
    public class UI
    {
        public string UIName;
        public SoundID UISound;
    }
    
    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.Space))
        {
            
        }
    }
    
    //----- Lancement de son -----//
    public void PlayMusic(string musicName)
    {
        Music music = musics.Find(m => m.musicName == musicName);

        if (music == null)
        {
            Debug.LogWarning($"Music not found : {musicName}");
            return;
        }

        BroAudio.Play(music.musicSound);
    }
    
    public void PlayUI(string uiName)
    {
        UI Ui = ui.Find(m => m.UIName == uiName);

        if (Ui == null)
        {
            Debug.LogWarning($"Music not found : {uiName}");
            return;
        }

        BroAudio.Play(Ui.UISound);
    }

    public void PlaySFX(SoundID name, Transform parent)
    {
        BroAudio.Play(name, parent);
    }
}
