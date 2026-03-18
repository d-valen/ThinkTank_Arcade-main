using System;
using System.Collections.Generic;

/// <summary>
/// Pure C# skill economy manager for RAM-costed abilities with cooldowns.
/// </summary>
public class SkillManager
{
    public enum SkillType
    {
        RowDelete,
        ThreatFreeze,
        PieceSwap
    }

    public struct SkillDefinition
    {
        public int ramCost;
        public float cooldownTime;

        public SkillDefinition(int ramCost, float cooldownTime)
        {
            this.ramCost = ramCost;
            this.cooldownTime = cooldownTime;
        }
    }

    /// <summary>
    /// Current available RAM.
    /// </summary>
    public int currentRam;

    /// <summary>
    /// Static skill definitions (RAM cost + cooldown duration).
    /// </summary>
    public readonly Dictionary<SkillType, SkillDefinition> skillDefinitions = new Dictionary<SkillType, SkillDefinition>();

    /// <summary>
    /// Runtime cooldown timers per skill (seconds remaining).
    /// </summary>
    public readonly Dictionary<SkillType, float> currentCooldowns = new Dictionary<SkillType, float>();

    public SkillManager(int startingRam = 0)
    {
        currentRam = Math.Max(0, startingRam);

        skillDefinitions[SkillType.RowDelete] = new SkillDefinition(ramCost: 30, cooldownTime: 8f);
        skillDefinitions[SkillType.ThreatFreeze] = new SkillDefinition(ramCost: 45, cooldownTime: 12f);
        skillDefinitions[SkillType.PieceSwap] = new SkillDefinition(ramCost: 20, cooldownTime: 5f);

        foreach (SkillType skill in skillDefinitions.Keys)
        {
            currentCooldowns[skill] = 0f;
        }
    }

    /// <summary>
    /// Decrements active cooldowns by deltaTime, clamped to zero.
    /// </summary>
    public void Tick(float deltaTime)
    {
        if (deltaTime <= 0f)
            return;

        List<SkillType> keys = new List<SkillType>(currentCooldowns.Keys);
        for (int i = 0; i < keys.Count; i++)
        {
            SkillType skill = keys[i];
            float remaining = currentCooldowns[skill];
            if (remaining <= 0f)
                continue;

            remaining -= deltaTime;
            if (remaining < 0f)
                remaining = 0f;

            currentCooldowns[skill] = remaining;
        }
    }

    /// <summary>
    /// Attempts to consume RAM and trigger a skill cooldown.
    /// Returns true only if RAM and cooldown checks both pass.
    /// </summary>
    public bool TryUseSkill(SkillType skill)
    {
        if (!skillDefinitions.TryGetValue(skill, out SkillDefinition def))
            return false;

        if (!currentCooldowns.TryGetValue(skill, out float cooldownRemaining))
            cooldownRemaining = 0f;

        bool hasRam = currentRam >= def.ramCost;
        bool cooldownReady = cooldownRemaining <= 0f;

        if (!hasRam || !cooldownReady)
            return false;

        currentRam -= def.ramCost;
        currentCooldowns[skill] = def.cooldownTime;
        return true;
    }
}
