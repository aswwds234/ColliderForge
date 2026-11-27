namespace ColliderForge
{
    // New assets use the PRD name. CharacterWorkspace and its MonoScript GUID remain intact.
    public sealed class CharacterAuthoringAsset : CharacterWorkspace
    {
        public CharacterAuthoringAsset(){schemaVersion=AuthoringMigration.CurrentSchema;}
    }
}
