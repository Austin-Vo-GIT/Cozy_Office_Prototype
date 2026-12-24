using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

// Implement this on task or shop scripts so CozySaveManager saves and restores their state.
public interface ICozySaveable
{
    string SaveId { get; }
    string CaptureStateJson();
    void RestoreStateJson(string json);
}

public class CozySaveManager : MonoBehaviour
{
    [Serializable]
    public class ModuleSaveEntry
    {
        public string saveId;
        public string jsonPayload;
    }

    [Serializable]
    public class GameSaveData
    {
        public bool firstMenuDismissed;

        // Rapport data
        public int rapportBalance;
        public int rapportLastAwardAmount;
        public string rapportPopupMessage;
        public List<string> rapportAwardedTasks = new List<string>();

        // State from task/shop scripts implementing ICozySaveable
        public List<ModuleSaveEntry> modules = new List<ModuleSaveEntry>();
    }

    [Header("Core References")]
    [SerializeField] private CozyRapport rapport;
    [SerializeField] private CozyGameMenu gameMenu;

    [Header("Save Settings")]
    [SerializeField] private bool loadOnStart = true;
    //[SerializeField] private bool saveOnQuit = true;
    [SerializeField] private string saveFileName = "cozy_game_save.json";

    public static CozySaveManager Instance { get; private set; }
    public string SaveFilePath => Path.Combine(Application.persistentDataPath, saveFileName);

    public event Action<GameSaveData> OnBeforeSave;
    public event Action<GameSaveData> OnAfterLoad;

    private readonly List<ICozySaveable> registeredModules = new List<ICozySaveable>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("Duplicate CozySaveManager found; disabling extra copy.", this);
            enabled = false;
            return;
        }
        Instance = this;
    }

    private void Start()
    {
        if (loadOnStart)
            LoadAll();
    }

    /*private void OnApplicationQuit()
    {
        if (saveOnQuit)
            SaveAll();
    }*/

    public void RegisterModule(ICozySaveable module)
    {
        if (module == null || string.IsNullOrWhiteSpace(module.SaveId)) return;

        if (!registeredModules.Contains(module))
            registeredModules.Add(module);

        // If LoadAll() already ran before this script registered, restore it now.
        if (hasLoadedOnce && lastLoadedModulePayloads.TryGetValue(module.SaveId, out string payload))
            module.RestoreStateJson(payload);
    }

    private readonly Dictionary<string, string> lastLoadedModulePayloads = new Dictionary<string, string>();
    private bool hasLoadedOnce;

    public void UnregisterModule(ICozySaveable module)
    {
        if (module == null) return;
        registeredModules.Remove(module);
    }

    public bool SaveAll()
    {
        try
        {
            GameSaveData data = new GameSaveData();

            if (gameMenu != null)
                data.firstMenuDismissed = gameMenu.FirstMenuDismissed;

            if (rapport != null)
                rapport.ExportSaveData(data);

            // Start with previously loaded/saved payloads so disabled modules aren't wiped out.
            Dictionary<string, string> combinedModules = new Dictionary<string, string>(lastLoadedModulePayloads);

            for (int i = 0; i < registeredModules.Count; i++)
            {
                ICozySaveable module = registeredModules[i];
                if (module == null || string.IsNullOrWhiteSpace(module.SaveId)) continue;

                string payload = module.CaptureStateJson();
                if (!string.IsNullOrEmpty(payload))
                    combinedModules[module.SaveId] = payload;
            }

            // Keep cache in sync with what we're writing to disk.
            lastLoadedModulePayloads.Clear();
            foreach (KeyValuePair<string, string> pair in combinedModules)
            {
                lastLoadedModulePayloads[pair.Key] = pair.Value;
                data.modules.Add(new ModuleSaveEntry
                {
                    saveId = pair.Key,
                    jsonPayload = pair.Value
                });
            }

            OnBeforeSave?.Invoke(data);

            string directory = Path.GetDirectoryName(SaveFilePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            string json = JsonUtility.ToJson(data, prettyPrint: true);
            File.WriteAllText(SaveFilePath, json);
            return true;
        }
        catch (Exception ex)
        {
            Debug.LogError($"Failed to save game state to '{SaveFilePath}': {ex.Message}", this);
            return false;
        }
    }

    public bool LoadAll()
    {
        if (!File.Exists(SaveFilePath))
            return false;

        try
        {
            string json = File.ReadAllText(SaveFilePath);
            if (string.IsNullOrWhiteSpace(json))
                return false;

            GameSaveData data = JsonUtility.FromJson<GameSaveData>(json);
            if (data == null)
                return false;

            if (gameMenu != null)
                gameMenu.SetFirstMenuDismissedFromSave(data.firstMenuDismissed);

            if (rapport != null)
                rapport.ImportSaveData(data);

            Dictionary<string, string> moduleMap = new Dictionary<string, string>();
            if (data.modules != null)
            {
                for (int i = 0; i < data.modules.Count; i++)
                {
                    ModuleSaveEntry entry = data.modules[i];
                    if (entry != null && !string.IsNullOrWhiteSpace(entry.saveId) && !moduleMap.ContainsKey(entry.saveId))
                        moduleMap.Add(entry.saveId, entry.jsonPayload);
                }
            }

            lastLoadedModulePayloads.Clear();
            foreach (KeyValuePair<string, string> pair in moduleMap)
                lastLoadedModulePayloads[pair.Key] = pair.Value;
            hasLoadedOnce = true;

            for (int i = 0; i < registeredModules.Count; i++)
            {
                ICozySaveable module = registeredModules[i];
                if (module == null) continue;

                if (moduleMap.TryGetValue(module.SaveId, out string payload))
                    module.RestoreStateJson(payload);
            }

            OnAfterLoad?.Invoke(data);
            return true;
        }
        catch (Exception ex)
        {
            Debug.LogError($"Failed to load game state from '{SaveFilePath}': {ex.Message}", this);
            return false;
        }
    }

    public void DeleteSave()
    {
        if (File.Exists(SaveFilePath))
            File.Delete(SaveFilePath);

        lastLoadedModulePayloads.Clear();
        hasLoadedOnce = false;
    }
}