using System;

namespace JueMingR.Features.Blueprint
{
    // One document owns the user intentions. Presentation and native consumers
    // read this value; neither keeps an independent enabled flag or category set.
    public struct BlueprintPreferences : IEquatable<BlueprintPreferences>
    {
        public const int AllReplacementCategories = 4095;
        public readonly bool GelToolbar, AutoBuild, SameTypeReplacement, AutoDemolish, RemoveConflicts;
        public readonly int ReplacementCategories;
        public BlueprintPreferences(bool gelToolbar, bool autoBuild)
            : this(gelToolbar, autoBuild, false, AllReplacementCategories) { }
        public BlueprintPreferences(bool gelToolbar, bool autoBuild, bool sameTypeReplacement, int replacementCategories)
            : this(gelToolbar, autoBuild, sameTypeReplacement, replacementCategories, false, false) { }
        public BlueprintPreferences(bool gelToolbar, bool autoBuild, bool sameTypeReplacement, int replacementCategories, bool autoDemolish, bool removeConflicts)
        {
            AutoDemolish = autoDemolish; RemoveConflicts = removeConflicts;
            if (replacementCategories < 0 || replacementCategories > AllReplacementCategories)
                throw new ArgumentOutOfRangeException(nameof(replacementCategories));
            GelToolbar = gelToolbar; AutoBuild = autoBuild;
            SameTypeReplacement = sameTypeReplacement; ReplacementCategories = replacementCategories;
        }
        public BlueprintPreferences WithGelToolbar(bool value)
        { return new BlueprintPreferences(value, AutoBuild, SameTypeReplacement, ReplacementCategories, AutoDemolish, RemoveConflicts); }
        public BlueprintPreferences WithAutoBuild(bool value)
        { return new BlueprintPreferences(GelToolbar, value, SameTypeReplacement, ReplacementCategories, AutoDemolish, RemoveConflicts); }
        public BlueprintPreferences WithSameTypeReplacement(bool value)
        { return new BlueprintPreferences(GelToolbar, AutoBuild, value, ReplacementCategories, AutoDemolish, RemoveConflicts); }
        public BlueprintPreferences WithReplacementCategories(int value)
        { return new BlueprintPreferences(GelToolbar, AutoBuild, SameTypeReplacement, value, AutoDemolish, RemoveConflicts); }
        public BlueprintPreferences WithAutoDemolish(bool value)
        { return new BlueprintPreferences(GelToolbar, AutoBuild, SameTypeReplacement, ReplacementCategories, value, RemoveConflicts); }
        public BlueprintPreferences WithRemoveConflicts(bool value)
        { return new BlueprintPreferences(GelToolbar, AutoBuild, SameTypeReplacement, ReplacementCategories, AutoDemolish, value); }
        public bool Equals(BlueprintPreferences other)
        { return GelToolbar == other.GelToolbar && AutoBuild == other.AutoBuild && AutoDemolish == other.AutoDemolish && RemoveConflicts == other.RemoveConflicts &&
            SameTypeReplacement == other.SameTypeReplacement && ReplacementCategories == other.ReplacementCategories; }
        public override bool Equals(object other)
        { return other is BlueprintPreferences && Equals((BlueprintPreferences)other); }
        public override int GetHashCode()
        { return (GelToolbar ? 1 : 0) | (AutoBuild ? 2 : 0) | (SameTypeReplacement ? 4 : 0) | (AutoDemolish ? 8 : 0) | (RemoveConflicts ? 16 : 0) | ReplacementCategories << 5; }
    }
}
