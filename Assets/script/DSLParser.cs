using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

#region Структуры данных сцены

[Serializable]
public class SceneData
{
    public string plotGoal;
    public string locationId;
    public RoomLayoutData roomLayout;
    public string worldState;
    public List<DialogueAction> timeline = new List<DialogueAction>();
    public string[] choices = new string[2];
    public string[] rawEnglishChoices = new string[2];
    public string[] choiceTones = new string[2];
    public int totalTicks;
}

[Serializable]
public class RoomLayoutData
{
    public string bgHex = "#1A1A1A";
    public string floorHex = "#333333";
    public float lightIntensity = 1.0f;
    public List<RoomPropSpawn> props = new List<RoomPropSpawn>();
}

[Serializable]
public struct RoomPropSpawn
{
    public string propName;
    public string size; // S, M, L
}

[Serializable]
public class DialogueAction
{
    public int startTick;
    public int endTick;
    public string characterName;
    public int emotionId;
    public int animId;
    public CustomPoseData customPose;
    public string text;
}

[Serializable]
public struct CustomPoseData
{
    public string head;
    public string leftArm;
    public string rightArm;
    public string body;

    public static CustomPoseData Default => new CustomPoseData
    {
        head = "center",
        leftArm = "center",
        rightArm = "center",
        body = "straight"
    };
}

#endregion

public class DSLParser : MonoBehaviour
{
    [Header("Настройки таймингов (10 тиков = 1 сек)")]
    public int initialDelayTicks = 5;
    public float ticksPerWord = 3.5f;
    public int minLineDurationTicks = 20;
    public int minPauseTicks = 5;
    public int maxPauseTicks = 10;

    private readonly Dictionary<string, CustomPoseData> poseCache = new Dictionary<string, CustomPoseData>();
    private readonly Dictionary<string, RoomLayoutData> roomCache = new Dictionary<string, RoomLayoutData>();

    public async Task<SceneData> GenerateAndParseSceneAsync(string userStatePrompt, DirectLLMClient llmClient, string previousLocationId = "")
    {
        SceneData scene = new SceneData { locationId = previousLocationId };
        if (llmClient == null) return scene;

        Task<RoomLayoutData> roomTask = null;
        Task<List<DialogueAction>> writerTask = null;

        await llmClient.StreamDirectorAsync(userStatePrompt, (rawCmd) =>
        {
            string cmd = rawCmd.Trim().TrimEnd(';').Trim();
            if (string.IsNullOrEmpty(cmd)) return;

            if (cmd.StartsWith("#LOC:", StringComparison.OrdinalIgnoreCase))
            {
                string newLoc = cmd.Substring(5).Trim();
                scene.locationId = newLoc;
                roomTask = GetOrGenerateRoomAsync(newLoc, llmClient);
            }
            else if (cmd.StartsWith("*"))
            {
                scene.worldState = cmd.Substring(1).Trim();
            }
            else if (cmd.StartsWith("@GOAL:", StringComparison.OrdinalIgnoreCase))
            {
                string goalPayload = cmd.Substring(6).Trim();
                scene.plotGoal = goalPayload; // <-- СОХРАНЯЕМ ПАМЯТЬ СОБЫТИЯ
                writerTask = GenerateDialoguesAsync(goalPayload, llmClient);
            }
            else if (cmd.StartsWith("?"))
            {
                ParseChoices(cmd.Substring(1), scene);
            }
        });

        if (roomTask != null)
            scene.roomLayout = await roomTask;

        if (writerTask != null)
            scene.timeline = await writerTask;

        if (scene.timeline.Count > 0)
        {
            int lastEnd = scene.timeline[scene.timeline.Count - 1].endTick;
            scene.totalTicks = lastEnd + UnityEngine.Random.Range(minPauseTicks, maxPauseTicks + 1);
        }
        else
        {
            scene.totalTicks = 50;
        }

        return scene;
    }

    private void ParseChoices(string rawChoices, SceneData scene)
    {
        string[] splitChoices = rawChoices.Split('|');
        for (int c = 0; c < 2; c++)
        {
            string rawOpt = c < splitChoices.Length ? splitChoices[c].Trim() : "[tac]Continue";
            scene.rawEnglishChoices[c] = rawOpt;

            if (rawOpt.StartsWith("[") && rawOpt.IndexOf(']') > 1)
            {
                int closeIdx = rawOpt.IndexOf(']');
                scene.choiceTones[c] = rawOpt.Substring(1, closeIdx - 1).Trim().ToLowerInvariant();
                scene.choices[c] = rawOpt.Substring(closeIdx + 1).Trim();
            }
            else
            {
                scene.choiceTones[c] = "tac";
                scene.choices[c] = rawOpt;
            }
        }
    }

    #region Воркер 1: Сценограф (2.5D-комната по #LOC)

    private async Task<RoomLayoutData> GetOrGenerateRoomAsync(string locCode, DirectLLMClient llmClient)
    {
        string key = locCode.ToLowerInvariant();
        if (roomCache.TryGetValue(key, out RoomLayoutData cached))
            return cached;

        string rawRoom = await llmClient.AskSceneGenAsync(locCode);
        RoomLayoutData layout = ParseRoomResponse(rawRoom);
        roomCache[key] = layout;
        return layout;
    }

    private RoomLayoutData ParseRoomResponse(string raw)
    {
        RoomLayoutData data = new RoomLayoutData();
        if (string.IsNullOrWhiteSpace(raw)) return data;

        string line = raw.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)[0].Trim().TrimEnd(';');
        string[] parts = line.Split('|');

        if (parts.Length >= 5 && parts[0].Trim().Equals("ROOM", StringComparison.OrdinalIgnoreCase))
        {
            data.bgHex = parts[1].Trim();
            data.floorHex = parts[2].Trim();
            float.TryParse(parts[3].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out data.lightIntensity);

            string[] propTokens = parts[4].Split(',');
            foreach (string token in propTokens)
            {
                string[] kv = token.Split(':');
                if (kv.Length >= 2)
                {
                    data.props.Add(new RoomPropSpawn
                    {
                        propName = kv[0].Trim(),
                        size = kv[1].Trim().ToUpperInvariant()
                    });
                }
            }
        }
        return data;
    }

    #endregion
    #region Воркер 2: Сценарист диалогов и позы

    private async Task<List<DialogueAction>> GenerateDialoguesAsync(string goalPayload, DirectLLMClient llmClient)
    {
        var actions = new List<DialogueAction>();
        string rawDialogues = await llmClient.AskWriterAsync(goalPayload);
        if (string.IsNullOrWhiteSpace(rawDialogues)) return actions;

        int currentTick = initialDelayTicks;
        string[] lines = rawDialogues.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim().TrimEnd(';').Trim();
            if (!line.Contains("|")) continue;

            string[] parts = line.Split(new[] { '|' }, 4);
            if (parts.Length < 4) continue;

            DialogueAction action = new DialogueAction
            {
                startTick = currentTick,
                characterName = parts[0].Trim(),
                emotionId = int.TryParse(parts[1].Trim(), out int em) ? em : 3,
                text = parts[3].Trim()
            };

            int wordCount = action.text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length;
            int duration = Mathf.Max(minLineDurationTicks, Mathf.RoundToInt(wordCount * ticksPerWord));
            action.endTick = currentTick + duration;

            string animToken = parts[2].Trim();
            if (animToken.StartsWith("0:"))
            {
                action.animId = 0;
                string poseDesc = animToken.Substring(2).Trim();
                action.customPose = await GetOrGeneratePoseAsync(poseDesc, action.text, llmClient);
            }
            else
            {
                action.animId = int.TryParse(animToken, out int an) ? an : 1;
            }

            actions.Add(action);
            currentTick = action.endTick + UnityEngine.Random.Range(minPauseTicks, maxPauseTicks + 1);
        }

        return actions;
    }

    private async Task<CustomPoseData> GetOrGeneratePoseAsync(string poseDesc, string dialogue, DirectLLMClient llmClient)
    {
        string key = poseDesc.ToLowerInvariant();
        if (poseCache.TryGetValue(key, out CustomPoseData cached))
            return cached;

        string rawPose = await llmClient.AskPoseAsync($"{poseDesc}|{dialogue}");
        CustomPoseData pose = CustomPoseData.Default;

        if (!string.IsNullOrWhiteSpace(rawPose))
        {
            string line = rawPose.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)[0].Trim().TrimEnd(';');
            string[] parts = line.Split('|');
            if (parts.Length >= 5 && parts[0].Trim().Equals("POSE", StringComparison.OrdinalIgnoreCase))
            {
                pose.head = parts[1].Trim().ToLowerInvariant();
                pose.leftArm = parts[2].Trim().ToLowerInvariant();
                pose.rightArm = parts[3].Trim().ToLowerInvariant();
                pose.body = parts[4].Trim().ToLowerInvariant();
            }
            else if (parts.Length == 4 && parts[0].Trim().Equals("POSE", StringComparison.OrdinalIgnoreCase))
            {
                pose.head = parts[1].Trim().ToLowerInvariant();
                pose.leftArm = parts[2].Trim().ToLowerInvariant();
                pose.rightArm = parts[2].Trim().ToLowerInvariant();
                pose.body = parts[3].Trim().ToLowerInvariant();
            }
        }

        poseCache[key] = pose;
        return pose;
    }

    #endregion
}
