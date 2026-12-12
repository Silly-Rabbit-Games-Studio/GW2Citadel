namespace GW2Citadel;

// Live values: seconds left, or stacks for Might/Stability. Null = boon not active (blank cell).
public sealed record BoonRow(string Player, string Profession, double? Quickness, double? Alacrity, double? Might, double? Protection, double? Fury, double? Regeneration, double? Resolution, double? Vigor, double? Stability, double? Aegis, double? Swiftness, double? Resistance);
