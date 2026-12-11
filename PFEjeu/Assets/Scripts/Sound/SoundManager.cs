using Ami.BroAudio.Runtime;
using UnityEngine;
using Ami.BroAudio;

public class SoundManager : MonoBehaviour
{
    [Header("music")]
    [SerializeField] private SoundID combatTheme ;
    public SoundID CombatTheme => combatTheme;
    
    [SerializeField] private SoundID villageTheme;
    public SoundID VillageTheme => villageTheme;
    
    [SerializeField] private SoundID introTheme;
    public SoundID IntroTheme => introTheme;
    
    [SerializeField] private SoundID gameOver;
    public SoundID GameOver  => gameOver;
    
    [SerializeField] private SoundID win;
    public SoundID Win => win;
    
    [Header("son")]
    [SerializeField] private SoundID ui;
    public SoundID UI => ui;
    
    [SerializeField] private SoundID validation;
    public SoundID Validation => validation;
    
    [SerializeField] private SoundID cancel;
    public SoundID Cancel => cancel;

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

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.Space))
        {
            BroAudio.Play(villageTheme);
        }
    }
    
    public void PlayMusic(SoundID name)
    {
        BroAudio.Play(name);
    }

    public void PlaySFX(SoundID name, Transform parent)
    {
        BroAudio.Play(name, parent);
    }
}
