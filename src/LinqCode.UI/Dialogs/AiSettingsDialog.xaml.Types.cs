using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Ai;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Dialogs;

public partial class AiSettingsDialog : Window
{
    // 列表行模型：profile 在表格里的可编辑字段 + 属性通知。
    private sealed class ProfileRow
    {
        public ProfileRow(AiProfile profile)
        {
            Id = profile.Id;
            Name = profile.Name;
            Endpoint = profile.Endpoint;
            Model = profile.Model;
            KeyReference = profile.KeyReference;
            Temperature = profile.Temperature;
            MaxOutputTokens = profile.MaxOutputTokens;
            RequestTimeoutSeconds = profile.RequestTimeoutSeconds;
            Enabled = profile.Enabled;
        }

        public string Id { get; }

        public string Name { get; set; }

        public string Endpoint { get; set; }

        public string Model { get; set; }

        public string KeyReference { get; set; }

        public float? Temperature { get; set; }

        public int MaxOutputTokens { get; set; }

        public int RequestTimeoutSeconds { get; set; }

        public bool Enabled { get; set; }

        public AiProfile ToProfile() => new(
            Id,
            Name,
            Endpoint,
            Model,
            KeyReference,
            Temperature,
            MaxOutputTokens,
            RequestTimeoutSeconds,
            Enabled);
    }
}