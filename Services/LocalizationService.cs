using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace GameSaveBackup.Services;

public sealed class LanguageOption
{
    public string Code { get; set; }
    public string DisplayName { get; set; }
    public override string ToString() => DisplayName;
}

public sealed class LocalizationService : INotifyPropertyChanged
{
    public const string SystemLanguage = "";
    private const string DefaultLanguageCode = "zh_CN";

    private static readonly Dictionary<string, string> DisplayNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["zh_CN"] = "简体中文",
        ["zh_TW"] = "繁體中文",
        ["en_US"] = "English",
        ["ja_JP"] = "日本語",
        ["ko_KR"] = "한국어",
        ["de_DE"] = "Deutsch",
        ["fr_FR"] = "Français",
        ["es_ES"] = "Español",
        ["ru_RU"] = "Русский"
    };

    public static LocalizationService Instance { get; private set; }

    public LocalizationService()
    {
        Instance = this;
    }

    private readonly Dictionary<string, Dictionary<string, string>> _translations = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
    private readonly ObservableCollection<LanguageOption> _languages = new ObservableCollection<LanguageOption>();
    private string _currentLanguage = DefaultLanguageCode;

    public event PropertyChangedEventHandler PropertyChanged;
    public event EventHandler LanguageChanged;

    public ObservableCollection<LanguageOption> Languages => _languages;
    public string CurrentLanguage => _currentLanguage;

    public string this[string key] => Get(key);

    public string Get(string key)
    {
        if (string.IsNullOrEmpty(key)) return key;
        if (_translations.TryGetValue(_currentLanguage, out Dictionary<string, string> current) && current.TryGetValue(key, out string value) && !string.IsNullOrEmpty(value)) return value;
        if (_translations.TryGetValue(DefaultLanguageCode, out Dictionary<string, string> fallback) && fallback.TryGetValue(key, out string fallbackValue) && !string.IsNullOrEmpty(fallbackValue)) return fallbackValue;
        return key;
    }

    public void Initialize(string requestedLanguage)
    {
        LoadFiles();
        string desired = string.IsNullOrEmpty(requestedLanguage) ? DetectSystemLanguage() : requestedLanguage;
        ApplyLanguage(desired);
    }

    public static string DetectSystemLanguage()
    {
        try
        {
            return CultureInfo.CurrentUICulture.Name.Replace('-', '_');
        }
        catch (Exception)
        {
            return DefaultLanguageCode;
        }
    }

    public void SetLanguage(string code)
    {
        ApplyLanguage(string.IsNullOrEmpty(code) ? DetectSystemLanguage() : code);
        AppLogger.Write("界面语言切换为: " + _currentLanguage);
    }

    private void LoadFiles()
    {
        _translations.Clear();
        _languages.Clear();
        string directory = Path.Combine(AppContext.BaseDirectory, "lang");
        if (!Directory.Exists(directory))
        {
            AppLogger.Write("翻译目录不存在: " + directory);
            return;
        }
        foreach (string file in Directory.GetFiles(directory, "*.ts").OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                string code = Path.GetFileNameWithoutExtension(file);
                XDocument document = XDocument.Load(file);
                XElement root = document.Root;
                if (root == null) continue;
                string declared = (string)root.Attribute("language");
                if (!string.IsNullOrEmpty(declared)) code = declared.Replace('-', '_');
                Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (XElement context in root.Elements("context"))
                {
                    foreach (XElement message in context.Elements("message"))
                    {
                        string source = (string)message.Element("source");
                        XElement translationNode = message.Element("translation");
                        if (string.IsNullOrEmpty(source) || translationNode == null) continue;
                        string type = (string)translationNode.Attribute("type");
                        if (type is "unfinished" or "vanished" or "obsolete") continue;
                        string translation = translationNode.Value;
                        if (string.IsNullOrEmpty(translation)) translation = source;
                        map[source] = translation;
                    }
                }
                _translations[code] = map;
                string display = DisplayNames.TryGetValue(code, out string name) ? name : code;
                _languages.Add(new LanguageOption { Code = code, DisplayName = display });
            }
            catch (Exception ex)
            {
                AppLogger.Write("加载翻译文件失败: " + file + " - " + ex.Message);
            }
        }
        foreach (LanguageOption option in _languages.Where(option => !string.Equals(option.Code, SystemLanguage, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            _languages.Add(new LanguageOption { Code = SystemLanguage, DisplayName = "跟随系统" });
            break;
        }
    }

    private void ApplyLanguage(string desired)
    {
        string resolved = ResolveLanguage(desired);
        if (string.Equals(resolved, _currentLanguage, StringComparison.OrdinalIgnoreCase) && _translations.Count > 0)
        {
            RaiseChanged();
            return;
        }
        _currentLanguage = resolved;
        AppLogger.Write("界面语言: " + desired + " -> " + _currentLanguage);
        RaiseChanged();
    }

    private string ResolveLanguage(string desired)
    {
        if (_translations.Count == 0) return DefaultLanguageCode;
        if (string.IsNullOrEmpty(desired))
        {
            string system = DetectSystemLanguage();
            if (_translations.ContainsKey(system)) return system;
            string prefix = system.Split('_')[0];
            foreach (string code in _translations.Keys)
            {
                if (string.Equals(code.Split('_')[0], prefix, StringComparison.OrdinalIgnoreCase)) return code;
            }
            return DefaultLanguageCode;
        }
        if (_translations.ContainsKey(desired)) return desired;
        string desiredPrefix = desired.Split('_')[0];
        foreach (string code in _translations.Keys)
        {
            if (string.Equals(code.Split('_')[0], desiredPrefix, StringComparison.OrdinalIgnoreCase)) return code;
        }
        return DefaultLanguageCode;
    }

    private void RaiseChanged()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        foreach (string key in _translations.Values.SelectMany(map => map.Keys).Distinct())
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(key));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("[" + key + "]"));
        }
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }
}
