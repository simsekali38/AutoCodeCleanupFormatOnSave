using System.ComponentModel;

namespace AutoCodeCleanupFormatOnSave
{
    internal class GeneralOptions : BaseOptionModel<GeneralOptions>
    {
        [Category("General")]
        [DisplayName("Enabled")]
        [Description("Specifies whether to run Code Clean up automatically on save or not.")]
        [DefaultValue(true)]
        public bool Enabled { get; set; } = true;

        [Category("General")]
        [DisplayName("Profile")]
        [Description("Specifies whether to run Code Clean up automatically on save or not.")]
        [DefaultValue(CodeCleanupProfile.Profile1)]
        [TypeConverter(typeof(EnumConverter))]
        public CodeCleanupProfile Profile { get; set; } = CodeCleanupProfile.Profile1;

        [Category("Cleanup")]
        [DisplayName("Fast mode (no tabs)")]
        [Description("Runs Code Cleanup using an invisible editor. Much faster on large solutions.")]
        [DefaultValue(true)]
        public bool FastMode { get; set; } = true;

        [Category("Cleanup")]
        [DisplayName("Comment removal mode")]
        [Description("Choose which comments to remove before cleanup.")]
        [DefaultValue(CommentRemovalMode.None)]
        public CommentRemovalMode CommentMode { get; set; } = CommentRemovalMode.None;

        [Category("StyleCop")]
        [DisplayName("Apply StyleCop fixes")]
        [Description("Applies StyleCop rules to fix code style issues (using directives order, formatting, etc.).")]
        [DefaultValue(true)]
        public bool ApplyStyleCopFixes { get; set; } = true;

        [Category("StyleCop")]
        [DisplayName("Regenerate XML documentation")]
        [Description("Removes existing XML docs and inserts auto-generated summaries/param tags.")]
        [DefaultValue(false)]
        public bool RegenerateXmlDocComments { get; set; } = false;

        public enum CodeCleanupProfile
        {
            Profile1,
            Profile2,
        }
    }
}
