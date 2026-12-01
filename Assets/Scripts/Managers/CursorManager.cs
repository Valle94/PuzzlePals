using UnityEngine;

public class CursorManager : MonoBehaviour
{
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        // MULTIPLAYER: after an online restart the player is already in the game, so keep the cursor locked
        if (Multiplayer.Instance != null && Multiplayer.Instance.LocalPlayer != null)
        {
            HideCursor();
            return;
        }

        ShowCursor();
    }

    // Update is called once per frame
    void Update()
    {

    }

    public void HideCursor()
    {
        Cursor.visible = false;
        Cursor.lockState = CursorLockMode.Locked;
    }

    public void ShowCursor()
    {
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.Confined;
    }
}
