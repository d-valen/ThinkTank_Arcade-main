using System;
using System.Collections.Generic;

/// <summary>
/// Pure C# 7-bag piece director with threat-reactive I-piece bias.
/// </summary>
public class PieceDirector
{
    public enum PieceType
    {
        I,
        J,
        L,
        O,
        S,
        T,
        Z
    }

    private readonly Queue<PieceType> pieceQueue = new Queue<PieceType>();
    private readonly Random rng = new Random();

    private readonly float _highThreatThreshold;
    private readonly float _lowThreatThreshold;

    /// <summary>
    /// Creates a new PieceDirector.
    /// Threshold values (0–100 scale) control when the I-piece bias activates.
    /// </summary>
    public PieceDirector(float highThreatThreshold = 80f, float lowThreatThreshold = 20f)
    {
        _highThreatThreshold = highThreatThreshold;
        _lowThreatThreshold  = lowThreatThreshold;
    }

    /// <summary>
    /// Generates a fresh shuffled 7-bag and enqueues it.
    /// Uses unbiased Fisher-Yates ordering.
    /// </summary>
    public void GenerateBag()
    {
        GenerateBagInternal(float.NaN);
    }

    /// <summary>
    /// Pops the next piece from the queue.
    /// If the queue is empty, generates the next bag first.
    /// Threat level drives I-piece bias in that newly generated bag.
    /// </summary>
    public PieceType GetNextPiece(float currentThreatLevel)
    {
        if (pieceQueue.Count == 0)
        {
            GenerateBagInternal(currentThreatLevel);
        }

        return pieceQueue.Dequeue();
    }

    private void GenerateBagInternal(float currentThreatLevel)
    {
        List<PieceType> bag = new List<PieceType>
        {
            PieceType.I,
            PieceType.J,
            PieceType.L,
            PieceType.O,
            PieceType.S,
            PieceType.T,
            PieceType.Z
        };

        // Fisher-Yates shuffle.
        for (int i = bag.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (bag[i], bag[j]) = (bag[j], bag[i]);
        }

        if (!float.IsNaN(currentThreatLevel))
        {
            float normalizedPercent = NormalizeThreatPercent(currentThreatLevel);

            if (normalizedPercent > _highThreatThreshold)
            {
                BiasIForward(bag);
            }
            else if (normalizedPercent < _lowThreatThreshold)
            {
                PushIToBack(bag);
            }
        }

        for (int i = 0; i < bag.Count; i++)
        {
            pieceQueue.Enqueue(bag[i]);
        }
    }

    private static float NormalizeThreatPercent(float threat)
    {
        // Supports 0-1 or 0-100 style input.
        if (threat <= 1f)
            return threat * 100f;

        return threat;
    }

    private void BiasIForward(List<PieceType> bag)
    {
        int iIndex = bag.IndexOf(PieceType.I);
        if (iIndex < 0)
            return;

        // Guarantee I appears earlier by placing it in the first half.
        int maxForwardIndex = 2; // indices 0..2 are "early" in a 7-bag
        int targetIndex = rng.Next(maxForwardIndex + 1);

        if (targetIndex != iIndex)
        {
            (bag[iIndex], bag[targetIndex]) = (bag[targetIndex], bag[iIndex]);
        }
    }

    private static void PushIToBack(List<PieceType> bag)
    {
        int iIndex = bag.IndexOf(PieceType.I);
        if (iIndex < 0)
            return;

        bag.RemoveAt(iIndex);
        bag.Add(PieceType.I);
    }
}
