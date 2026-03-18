using System.Collections.Generic;
using UnityEngine;

namespace ThinkTank.Campaign
{
    /// <summary>
    /// Holds the sequence of enemies for an 8-level campaign run.
    /// Create via Assets -> Create -> ThinkTankArcade -> Campaign Data
    /// </summary>
    [CreateAssetMenu(fileName = "CampaignData", menuName = "ThinkTankArcade/Campaign Data")]
    public class CampaignData : ScriptableObject
    {
        [Tooltip("The ordered list of enemies the player faces in this campaign.")]
        public List<EnemyProfile> levels = new List<EnemyProfile>();

        /// <summary>
        /// Returns the profile at the requested index, clamping to the max available.
        /// Returns null if the list is completely empty.
        /// </summary>
        public EnemyProfile GetProfileForLevel(int levelIndex)
        {
            if (levels == null || levels.Count == 0)
                return null;

            int clampedIndex = Mathf.Clamp(levelIndex, 0, levels.Count - 1);
            return levels[clampedIndex];
        }
    }
}
