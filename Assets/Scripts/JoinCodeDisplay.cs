using TMPro;
using UnityEngine;

// Shows the host's join code so they can tell their friend.
public class JoinCodeDisplay : MonoBehaviour
{
    [SerializeField] private TMP_Text codeText;

    void Update()
    {
        if (codeText == null || Multiplayer.Instance == null) { return; }

        string code = Multiplayer.Instance.JoinCode;
        codeText.text = string.IsNullOrEmpty(code) ? "" : "Join Code: " + code;
    }
}