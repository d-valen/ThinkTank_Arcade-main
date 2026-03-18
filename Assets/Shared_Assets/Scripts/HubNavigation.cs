using UnityEngine;
using UnityEngine.SceneManagement;

namespace ThinkTank.Shared
{
    /// <summary>
    /// A simple, modular script to allow any mini-game to return to the Hub.
    /// Place this on your "Back" button in the mini-game scenes.
    /// </summary>
    public class HubNavigation : MonoBehaviour
    {
        private const string HUB_SCENE = "MainMenu";

        public void ReturnToHub()
        {
            Debug.Log("Returning to Hub Scene...");
            // Automatically unloads the current mini-game and loads the Hub
            SceneManager.LoadScene(HUB_SCENE); 
        }
    }
}