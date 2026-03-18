using DG.Tweening;
using UnityEngine;

/// <summary>
/// Camera juice effects for gameplay impacts like piece snaps.
/// Attach to the Main Camera.
/// </summary>
public class CameraJuice : MonoBehaviour
{
    private void OnEnable()
    {
        GameEvents.OnPieceSnapped += TriggerPieceSnapBump;
    }

    private void OnDisable()
    {
        GameEvents.OnPieceSnapped -= TriggerPieceSnapBump;
    }

    public void TriggerPieceSnapBump()
    {
        transform.DOShakePosition(
            duration: 0.08f,
            strength: new Vector3(0f, 0.2f, 0f),
            vibrato: 6,
            randomness: 0f,
            snapping: false,
            fadeOut: true);
    }
}
