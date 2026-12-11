using UnityEngine;

public class Test : MonoBehaviour
{

    public void Play()
    {
        Debug.Log(SoundManager.Instance == null
            ? "SoundManager est null"
            : "SoundManager existe");

        if (SoundManager.Instance == null)
            return;
        
        SoundManager.Instance.PlayMusic(SoundManager.Instance.VillageTheme);

        Debug.Log(SoundManager.Instance.VillageTheme);
    }
}
