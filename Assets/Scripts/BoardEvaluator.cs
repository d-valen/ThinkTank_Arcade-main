using UnityEngine;

/// <summary>
/// Pure board-math evaluator for a 2D grid.
/// Computes a weighted danger score from aggregate height, holes, and bumpiness.
/// </summary>
public class BoardEvaluator : MonoBehaviour
{
    private const float HeightWeight = 0.51f;
    private const float HolesWeight = 0.36f;
    private const float BumpinessWeight = 0.18f;

    /// <summary>
    /// Calculates a weighted danger score for the given grid.
    /// Grid convention: null = empty, non-null = occupied block.
    /// </summary>
    public float CalculateDangerScore(Transform[,] grid)
    {
        if (grid == null)
            return 0f;

        int width = grid.GetLength(0);
        int height = grid.GetLength(1);

        if (width == 0 || height == 0)
            return 0f;

        int aggregateHeight = 0;
        int holes = 0;
        int bumpiness = 0;

        int[] columnHeights = new int[width];

        for (int x = 0; x < width; x++)
        {
            int columnHeight = 0;
            bool foundTopBlock = false;

            // Scan from top to bottom to find highest occupied cell.
            for (int y = 0; y < height; y++)
            {
                if (grid[x, y] != null)
                {
                    columnHeight = height - y;
                    foundTopBlock = true;
                    break;
                }
            }

            columnHeights[x] = columnHeight;
            aggregateHeight += columnHeight;

            // Count holes: empty cells below the highest occupied cell.
            if (foundTopBlock)
            {
                int topOccupiedY = height - columnHeight;
                for (int y = topOccupiedY + 1; y < height; y++)
                {
                    if (grid[x, y] == null)
                    {
                        holes++;
                    }
                }
            }
        }

        for (int x = 0; x < width - 1; x++)
        {
            bumpiness += Mathf.Abs(columnHeights[x] - columnHeights[x + 1]);
        }

        float score =
            (aggregateHeight * HeightWeight) +
            (holes * HolesWeight) +
            (bumpiness * BumpinessWeight);

        return score;
    }
}
