using UnityEngine;

namespace Kopernicus.UI.MissingTexturesPopup;

internal class DestroyOnSceneChange : MonoBehaviour
{
    void OnGameSceneLoadRequested(GameScenes _)
    {
        Destroy(gameObject);
    }

    void Awake()
    {
        GameEvents.onGameSceneLoadRequested.Add(OnGameSceneLoadRequested);
    }

    void OnDestroy()
    {
        GameEvents.onGameSceneLoadRequested.Remove(OnGameSceneLoadRequested);
    }
}

