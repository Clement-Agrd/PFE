using Ami.BroAudio.Runtime;
using UnityEngine;
using Ami.BroAudio;

public class SoundManager : MonoBehaviour
{
    [SerializeField] private SoundID combatTheme;
    [SerializeField] private SoundID villageTheme;
    [SerializeField] private SoundID introTheme;

    void Awake()
    {
        PlayMusic(villageTheme);
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.Space))
        {
            BroAudio.Play(combatTheme);
        }
    }
    
    public void PlayMusic(SoundID music)
    {
        BroAudio.Play(music);
    }
}
