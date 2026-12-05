namespace TacitMemory.Core;

public static class ToolValues
{
    public static class WritePageOps
    {
        public const string Create = "create";
        public const string UpsertSection = "upsert_section";
        public const string DeleteSection = "delete_section";
        public const string UpdateHeader = "update_header";
    }

    public static class PageTypes
    {
        public const string Incident = "incident";

        public const string Decision = "decision";

        public const string Entity = "entity";

        public const string Work = "work";

        public static readonly IReadOnlyList<string> All = [Incident, Decision, Entity, Work];
    }

    public static class WritePersonaOps
    {
        public const string Add = "add";
        public const string Propose = "propose";
        public const string Replace = "replace";
        public const string Delete = "delete";
    }

    public static class PersonaSections
    {
        public const string RedLines = "red_lines";
        public const string WorkingRules = "working_rules";
        public const string Preferences = "preferences";
        public const string Profile = "profile";
    }

    public static class RecallKinds
    {
        public const string Pages = "pages";
        public const string Activities = "activities";
        public const string Rules = "rules";
        public const string Persona = "persona";
    }
}
