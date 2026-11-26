using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using Newtonsoft.Json;
using ProtoBuf;
using TotS;
using TotS.DateTime;
using TotS.SaveGame;
using TotS.Animals;
using TotS.Character;
using TotS.Unlock;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

namespace UnofficialPatch.Patches;

/// <summary>
/// The main menu shows a view of the world near where the Continue save was made, at that save's time of day, instead
/// of always the same video of the mill. The game's background is in its menu UI (<c>FrontEndUI</c>): "Still BG", an
/// image, under "Animated BG", a RawImage a VideoPlayer plays a looping clip into. This mod ships pictures recorded
/// around the world at several times of day (no hobbits, animals, guide bird or UI: <see cref="MenuBackgroundRecorder"/>),
/// listed in <c>MenuBackgrounds/index.json</c>. On the main menu it reads the Continue save's player position and clock
/// from the save file (the game's own blocks, nothing loaded), picks the nearest place's picture closest in time, and
/// lays it over the video, slowly zooming. A save with a picture of its own (<see cref="SavePictures"/>) shows that
/// instead. A save with no place near, or an unreadable one, keeps the game's video. <c>Main Menu</c> / <c>Place
/// Background</c> turns all of it off (no pictures taken, none shown); <c>Picture Each Save</c> only the saves' own.
/// </summary>
internal static class MenuBackgrounds
{
    /// <summary>A place pictures were recorded at: where the player stood, and one picture per time of day.</summary>
    internal sealed class Location
    {
        public string name;
        public float x, y, z;
        /// <summary>Optional: an interior. A save standing in it uses this location, however near another is.</summary>
        public Interior interior;
        public List<Picture> pictures = new();

        [JsonIgnore] public Vector3 Position => new(x, y, z);
    }

    internal sealed class Picture
    {
        public string file;
        /// <summary>The time of day it shows, in hours (0 to 24).</summary>
        public float hour;
    }

    /// <summary>An interior: its floor's height range and boxes [x0, z0, x1, z1] (the game's own area for it, as the recorder scanned it).</summary>
    internal sealed class Interior
    {
        public float[] floor;
        public List<float[]> boxes;

        internal bool Contains(Vector3 point)
        {
            if (floor is not { Length: 2 } || boxes == null || point.y < floor[0] - 0.5f || point.y > floor[1] + 1.5f)
            {
                return false;
            }
            return boxes.Any(b => b.Length == 4 && point.x >= b[0] && point.x <= b[2] && point.z >= b[1] && point.z <= b[3]);
        }
    }

    private sealed class Index
    {
        public List<Location> locations = new();
    }

    private const float MaxDistance = 250f;

    private static List<Location> s_Locations;

    internal static string Folder => Path.Combine(Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? ".", "MenuBackgrounds");

    internal static List<Location> Locations
    {
        get
        {
            if (s_Locations == null)
            {
                s_Locations = new List<Location>();
                string path = Path.Combine(Folder, "index.json");
                try
                {
                    if (File.Exists(path))
                    {
                        s_Locations = (JsonConvert.DeserializeObject<Index>(File.ReadAllText(path))?.locations ?? new List<Location>())
                            .Where(l => l.pictures is { Count: > 0 }).ToList();
                    }
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning($"[MenuBackground] could not read {path}: {e.Message}");
                }
            }
            return s_Locations;
        }
    }

    /// <summary>The picture for a place and a time of day (hours, 0 to 24): the interior it is in, else the nearest
    /// location within <see cref="MaxDistance"/>; then that location's picture nearest in time.</summary>
    internal static Picture Pick(Vector3 position, float hour, out string why)
    {
        Location location = Locations.FirstOrDefault(l => l.interior != null && l.interior.Contains(position));
        if (location != null)
        {
            why = $"inside {location.name}";
        }
        else
        {
            location = Locations.Where(l => l.interior == null).OrderBy(l => Vector3.Distance(l.Position, position)).FirstOrDefault();
            if (location == null || Vector3.Distance(location.Position, position) > MaxDistance)
            {
                why = Locations.Count == 0 ? "no pictures" : "no place near";
                return null;
            }
            why = $"{Vector3.Distance(location.Position, position):0} m from {location.name}";
        }
        Picture picked = location.pictures.OrderBy(p => HoursApart(p.hour, hour)).First();
        why += $", the {picked.hour:0.#}h picture for {hour:0.#}h";
        return picked;
    }

    private static float HoursApart(float a, float b)
    {
        float d = Mathf.Abs(a - b) % 24f;
        return Mathf.Min(d, 24f - d);
    }
}

/// <summary>Reads the player's position and the clock from a save file's own blocks, without loading it.</summary>
internal static class SavePlace
{
    internal readonly struct Place
    {
        internal readonly Vector3 Position;
        internal readonly float Hour;

        internal Place(Vector3 position, float hour)
        {
            Position = position;
            Hour = hour;
        }
    }

    /// <summary>The file is laid out as the game's <c>SaveOperation</c> writes it: metadata, a block count, then per
    /// system its key, length and bytes, each block starting with the system's version.</summary>
    internal static Place? Read(SaveGameManager.ISaveFile file, MemoryStream stream)
    {
        if (file.SaveVersion < 2 || file.SaveVersion > 5)
        {
            return null;
        }
        stream.Position = 0;
        file.SkipMetaData(stream);
        using BinaryReader reader = new(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        Vector3? position = null;
        float? hour = null;
        int count = reader.ReadInt32();
        for (int i = 0; i < count && (position == null || hour == null); i++)
        {
            string key = reader.ReadString();
            int length = reader.ReadInt32();
            long next = stream.Position + length;
            if (length > 4 && key == "Player")
            {
                int version = reader.ReadInt32();
                if (version == 2)
                {
                    position = Serializer.DeserializeWithLengthPrefix<PlayerManager.PersistentDataV2>(stream, PrefixStyle.Fixed32).Position;
                }
            }
            else if (length > 4 && key == "DateTime")
            {
                reader.ReadInt32();
                DateTimeManager.PersistentData clock = Serializer.DeserializeWithLengthPrefix<DateTimeManager.PersistentData>(stream, PrefixStyle.Fixed32);
                hour = clock.Hour % 12 + (clock.Period == ShireTime.PeriodEnum.PM ? 12 : 0) + clock.Minute / 60f;
            }
            stream.Position = next;
        }
        return position.HasValue ? new Place(position.Value, hour ?? 12f) : null;
    }
}

/// <summary>The picture over the menu's video, under the menu's pages, zooming slowly in and out.</summary>
internal sealed class MenuBackgroundView : MonoBehaviour
{
    private const float FadeSeconds = 0.6f;

    private RectTransform m_Image;
    private RawImage m_Raw;
    private Texture2D m_Texture;
    private float m_Started;

    internal static string LastChoice { get; private set; } = "";

    internal static void Show(FrontEndUI frontEnd)
    {
        if (!SaveGameManager.Exists || !SaveGameManager.Instance.CanContinue(out SaveGameManager.ISaveFile file) || file == null)
        {
            return;
        }
        frontEnd.gameObject.AddComponent<MenuBackgroundLoader>().Begin(frontEnd, file);
    }

    private sealed class MenuBackgroundLoader : MonoBehaviour
    {
        internal void Begin(FrontEndUI frontEnd, SaveGameManager.ISaveFile file) => StartCoroutine(Load(frontEnd, file));

        private IEnumerator Load(FrontEndUI frontEnd, SaveGameManager.ISaveFile file)
        {
            SavePictures.Prune();
            string own = SavePictures.PictureFor(file, out string ownWhy);
            if (own != null)
            {
                LastChoice = $"'{file.DisplayName}': its own picture ({ownWhy})";
                Plugin.Log.LogInfo($"[MenuBackground] {LastChoice}");
                if (frontEnd != null)
                {
                    Attach(frontEnd, own);
                }
                Destroy(this);
                yield break;
            }
            MemoryStream stream = new();
            Task read;
            try
            {
                read = file.AsyncRead(stream);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"[MenuBackground] could not read the Continue save: {e.Message}");
                yield break;
            }
            while (!read.IsCompleted)
            {
                yield return null;
            }
            // The game's AsyncRead finishes with the file's disposal, a moment after the copy.
            yield return null;
            MenuBackgrounds.Picture picture = null;
            try
            {
                SavePlace.Place? place = SavePlace.Read(file, stream);
                if (place == null)
                {
                    LastChoice = $"'{file.DisplayName}': no player position in the save";
                }
                else
                {
                    picture = MenuBackgrounds.Pick(place.Value.Position, place.Value.Hour, out string why);
                    LastChoice = $"'{file.DisplayName}' ({ownWhy}) at {place.Value.Position} {place.Value.Hour:0.0}h: {(picture != null ? picture.file : "the game's own video")} ({why})";
                }
            }
            catch (Exception e)
            {
                LastChoice = $"'{file.DisplayName}': could not read its place: {e.Message}";
            }
            finally
            {
                stream.Dispose();
            }
            Plugin.Log.LogInfo($"[MenuBackground] {LastChoice}");
            if (picture != null && frontEnd != null)
            {
                Attach(frontEnd, Path.Combine(MenuBackgrounds.Folder, picture.file));
            }
            Destroy(this);
        }
    }

    private static void Attach(FrontEndUI frontEnd, string path)
    {
        if (!File.Exists(path))
        {
            Plugin.Log.LogWarning($"[MenuBackground] missing picture {path}");
            return;
        }
        Texture2D texture = new(2, 2, TextureFormat.RGB24, mipChain: false);
        if (!texture.LoadImage(File.ReadAllBytes(path)))
        {
            Destroy(texture);
            return;
        }
        texture.wrapMode = TextureWrapMode.Clamp;

        Transform animated = frontEnd.transform.Find("Animated BG");
        GameObject imageObject = new("UnofficialPatch.MenuBackground", typeof(RectTransform));
        imageObject.transform.SetParent(frontEnd.transform, worldPositionStays: false);
        imageObject.transform.SetSiblingIndex(animated != null ? animated.GetSiblingIndex() + 1 : 0);
        RectTransform rect = (RectTransform)imageObject.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        RawImage image = imageObject.AddComponent<RawImage>();
        image.texture = texture;
        image.raycastTarget = false;
        image.color = new Color(1f, 1f, 1f, 0f);
        AspectRatioFitter fitter = imageObject.AddComponent<AspectRatioFitter>();
        fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        fitter.aspectRatio = texture.width / (float)texture.height;
        MenuBackgroundView view = imageObject.AddComponent<MenuBackgroundView>();
        view.m_Image = rect;
        view.m_Raw = image;
        view.m_Texture = texture;
        view.m_Started = Time.unscaledTime;
    }

    private void Update()
    {
        float age = Time.unscaledTime - m_Started;
        if (m_Raw.color.a < 1f)
        {
            m_Raw.color = new Color(1f, 1f, 1f, Mathf.Clamp01(age / FadeSeconds));
            if (m_Raw.color.a >= 1f)
            {
                // Covered now: the game's video need not play underneath.
                foreach (VideoPlayer player in transform.parent.GetComponentsInChildren<VideoPlayer>())
                {
                    player.Pause();
                }
            }
        }
        float zoom = 1.02f + 0.05f * (0.5f - 0.5f * Mathf.Cos(age / 40f * Mathf.PI * 2f));
        m_Image.localScale = new Vector3(zoom, zoom, 1f);
    }

    private void OnDestroy()
    {
        if (m_Texture != null)
        {
            Destroy(m_Texture);
        }
    }
}

/// <summary>
/// Each save's own picture: when a save is written (the game's <c>SaveGameManager.SaveGame</c>: the Lorebook's save, a
/// slot, an autosave) the game camera's view is recorded without hobbits, animals, the guide bird or UI and kept under
/// the save's name in this mod's folder of the game's data (not the save folder, which Steam Cloud syncs). A save
/// made while the camera shows no play (an autosave as a new day starts, during its fade) is recorded once the player
/// can move again, within <see cref="PendingSeconds"/>. The main menu prefers the Continue save's own picture to the
/// shipped ones; a picture older than its save (made with this setting off) is ignored. Pictures of saves that no
/// longer exist are deleted at the main menu.
/// </summary>
internal sealed class SavePictures : MonoBehaviour
{
    private const float PendingSeconds = 180f;
    private const float SettleSeconds = 2f;
    private const int Width = 1600;
    private const int Quality = 80;

    private string m_Pending;
    private float m_PendingUntil;
    private float m_FreeSince = -1f;

    internal static SavePictures Instance { get; private set; }

    internal static string Folder => Path.Combine(Application.persistentDataPath, "UnofficialPatch", "SavePictures");

    internal static string LastEvent { get; private set; } = "";

    internal static void Create(GameObject host) => Instance = host.AddComponent<SavePictures>();

    private static bool Enabled => Plugin.MenuBackgroundEnabled && Plugin.SavePicturesEnabled;

    private static string PathFor(string saveName) => Path.Combine(Folder, saveName + ".jpg");

    /// <summary>The save's own picture, if it has one at least as new as the save itself.</summary>
    internal static string PictureFor(SaveGameManager.ISaveFile file, out string why)
    {
        if (!Plugin.SavePicturesEnabled)
        {
            why = "own pictures off";
            return null;
        }
        string path = PathFor(file.DisplayName);
        if (!File.Exists(path))
        {
            why = "no picture of its own";
            return null;
        }
        if (SaveFilePath(file) is { } savePath && File.Exists(savePath)
            && File.GetLastWriteTimeUtc(path) < File.GetLastWriteTimeUtc(savePath).AddMinutes(-10))
        {
            why = "its picture is older than the save";
            return null;
        }
        why = "taken when it was saved";
        return path;
    }

    private static string SaveFilePath(SaveGameManager.ISaveFile file) =>
        file is SaveGameManager.SaveFileSystemWin32.SaveFileWin32 win32 ? win32.m_FilePath : null;

    /// <summary>Deletes the pictures of saves the game no longer lists (deleted, rotated autosaves).</summary>
    internal static void Prune()
    {
        try
        {
            if (!Directory.Exists(Folder) || !SaveGameManager.Exists || SaveGameManager.Instance.m_FileSystem == null)
            {
                return;
            }
            HashSet<string> saves = new(SaveGameManager.Instance.m_FileSystem.GetFiles().Select(f => f.DisplayName), StringComparer.OrdinalIgnoreCase);
            if (saves.Count == 0)
            {
                return;
            }
            foreach (string picture in Directory.GetFiles(Folder, "*.jpg"))
            {
                if (!saves.Contains(Path.GetFileNameWithoutExtension(picture)))
                {
                    File.Delete(picture);
                }
            }
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"[MenuBackground] could not tidy the save pictures: {e.Message}");
        }
    }

    internal void SaveStarted(string saveName)
    {
        if (!Enabled || string.IsNullOrEmpty(saveName))
        {
            return;
        }
        if (CameraShowsPlay())
        {
            Take(saveName, "as it was saved");
        }
        else
        {
            m_Pending = saveName;
            m_PendingUntil = Time.unscaledTime + PendingSeconds;
            LastEvent = $"'{saveName}': waiting for the player to be free";
            Plugin.Log.LogInfo($"[MenuBackground] {LastEvent}");
        }
    }

    private void Update()
    {
        if (m_Pending == null)
        {
            return;
        }
        if (!Enabled || Time.unscaledTime > m_PendingUntil)
        {
            LastEvent = $"'{m_Pending}': no picture (the player was not free in time)";
            Plugin.Log.LogInfo($"[MenuBackground] {LastEvent}");
            m_Pending = null;
            return;
        }
        if (!FreeRoaming())
        {
            m_FreeSince = -1f;
            return;
        }
        if (m_FreeSince < 0f)
        {
            m_FreeSince = Time.unscaledTime;
        }
        if (Time.unscaledTime - m_FreeSince >= SettleSeconds)
        {
            string save = m_Pending;
            m_Pending = null;
            Take(save, "once the player was free");
        }
    }

    /// <summary>The player is roaming with nothing on top (no menu, dialogue, cutscene, night or loading).</summary>
    private static bool FreeRoaming() =>
        TotsGameStates.Exists && TotsGameStates.Instance.InteractionGameState?.DefaultState != null
        && TotsGameStates.Instance.InteractionGameState.DefaultState.IsActive && HasPlayer();

    /// <summary>The camera shows the world as the player plays it: roaming, perhaps under the pause menu, but not a
    /// night, a cutscene or a load.</summary>
    private static bool CameraShowsPlay()
    {
        if (!TotsGameStates.Exists || !HasPlayer())
        {
            return false;
        }
        TotsGameStates states = TotsGameStates.Instance;
        if (states.InteractionGameState?.DefaultState == null || !states.InteractionGameState.DefaultState.IsAwake)
        {
            return false;
        }
        return !(states.DayTransitionGameState?.IsAwake ?? false) && !(states.QuestCutSceneState?.IsAwake ?? false);
    }

    private static bool HasPlayer() => Camera.main != null && TotS.PlayerManager.TryGetActivePlayer(out TotS.Player player) && player != null;

    private static void Take(string saveName, string when)
    {
        try
        {
            (Vector3 position, Quaternion rotation) = PulledBack(Camera.main.transform);
            Directory.CreateDirectory(Folder);
            MenuBackgroundRecorder.Record(PathFor(saveName), Width, Quality, position, rotation);
            LastEvent = $"'{saveName}': picture taken {when}";
            Plugin.Log.LogInfo($"[MenuBackground] {LastEvent}");
        }
        catch (Exception e)
        {
            LastEvent = $"'{saveName}': no picture ({e.Message})";
            Plugin.Log.LogWarning($"[MenuBackground] {LastEvent}");
        }
    }

    /// <summary>The game camera's pose, moved back and up a little for a wider view where nothing is in the way.</summary>
    private static (Vector3, Quaternion) PulledBack(Transform camera)
    {
        Vector3 start = camera.position;
        Vector3 wanted = start - camera.forward * 1.5f + Vector3.up * 0.6f;
        Vector3 direction = wanted - start;
        float distance = direction.magnitude;
        if (Physics.SphereCast(start, 0.25f, direction / distance, out RaycastHit hit, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            wanted = start + direction / distance * Mathf.Max(0f, hit.distance - 0.2f);
        }
        return (wanted, camera.rotation);
    }
}

/// <summary>
/// Records a menu picture: renders the game camera (at its own pose or one given) into a texture, so without the
/// HUD, with every hobbit (the player's too), animal, fish shadow and ripple, the guide bird, the sparkles on things to use and world-space UI hidden for that
/// one render. Used for each save's own picture (<see cref="SavePictures"/>), and by the control tools to record the
/// pictures this mod ships.
/// </summary>
internal static class MenuBackgroundRecorder
{
    internal static (Vector3 position, Quaternion rotation) Record(string path, int width, int quality, Vector3? position, Quaternion? rotation)
    {
        Camera camera = Camera.main ?? throw new InvalidOperationException("no main camera");
        int height = Mathf.RoundToInt(width * 9f / 16f);
        Transform cameraTransform = camera.transform;
        Vector3 oldPosition = cameraTransform.position;
        Quaternion oldRotation = cameraTransform.rotation;
        Vector3 usedPosition = position ?? oldPosition;
        Quaternion usedRotation = rotation ?? oldRotation;
        List<Renderer> renderers = new();
        List<Canvas> canvases = new();
        RenderTexture target = new(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        RenderTexture previousTarget = camera.targetTexture;
        float previousAspect = camera.aspect;
        try
        {
            Hide(renderers, canvases);
            cameraTransform.SetPositionAndRotation(usedPosition, usedRotation);
            camera.targetTexture = target;
            camera.aspect = width / (float)height;
            camera.Render();
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            File.WriteAllBytes(path, Encode(target, quality));
        }
        finally
        {
            camera.targetTexture = previousTarget;
            camera.aspect = previousAspect;
            camera.ResetAspect();
            cameraTransform.SetPositionAndRotation(oldPosition, oldRotation);
            foreach (Renderer renderer in renderers)
            {
                if (renderer != null)
                {
                    renderer.forceRenderingOff = false;
                }
            }
            foreach (Canvas canvas in canvases)
            {
                if (canvas != null)
                {
                    canvas.enabled = true;
                }
            }
            target.Release();
            UnityEngine.Object.Destroy(target);
        }
        return (usedPosition, usedRotation);
    }

    private static void Hide(List<Renderer> renderers, List<Canvas> canvases)
    {
        void HideUnder(Component root)
        {
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(includeInactive: true))
            {
                if (!renderer.forceRenderingOff)
                {
                    renderer.forceRenderingOff = true;
                    renderers.Add(renderer);
                }
            }
        }
        foreach (CharacterBase character in UnityEngine.Object.FindObjectsOfType<CharacterBase>())
        {
            HideUnder(character);
        }
        foreach (Animal animal in UnityEngine.Object.FindObjectsOfType<Animal>())
        {
            HideUnder(animal);
        }
        foreach (AnimalAnimator animal in UnityEngine.Object.FindObjectsOfType<AnimalAnimator>())
        {
            HideUnder(animal);
        }
        foreach (PlayerChickens chickens in UnityEngine.Object.FindObjectsOfType<PlayerChickens>())
        {
            HideUnder(chickens);
        }
        foreach (TotS.Fishing.MysteryFishable fish in UnityEngine.Object.FindObjectsOfType<TotS.Fishing.MysteryFishable>())
        {
            HideUnder(fish);
        }
        // The sparkles that mark what can be used or looked at (each interactable's "InteractionSparkles")
        foreach (Interactable interactable in UnityEngine.Object.FindObjectsOfType<Interactable>())
        {
            Transform sparkles = interactable.transform.Find("InteractionSparkles");
            if (sparkles != null)
            {
                HideUnder(sparkles);
            }
        }
        // The fishing spots' targets and ripples (children of the fishing manager)
        foreach (TotS.Fishing.FishingManager fishing in UnityEngine.Object.FindObjectsOfType<TotS.Fishing.FishingManager>())
        {
            HideUnder(fishing);
        }
        foreach (TotS.Navigation.NavigationBird bird in UnityEngine.Object.FindObjectsOfType<TotS.Navigation.NavigationBird>())
        {
            HideUnder(bird);
        }
        foreach (TotS.Navigation.NavigationIndicator indicator in UnityEngine.Object.FindObjectsOfType<TotS.Navigation.NavigationIndicator>())
        {
            HideUnder(indicator);
        }
        foreach (Canvas canvas in UnityEngine.Object.FindObjectsOfType<Canvas>())
        {
            if (canvas.enabled && canvas.renderMode == RenderMode.WorldSpace)
            {
                canvas.enabled = false;
                canvases.Add(canvas);
            }
        }
    }

    private static byte[] Encode(RenderTexture source, int quality)
    {
        RenderTexture previous = RenderTexture.active;
        Texture2D texture = new(source.width, source.height, TextureFormat.RGB24, mipChain: false);
        try
        {
            RenderTexture.active = source;
            texture.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
            texture.Apply();
            return texture.EncodeToJPG(quality);
        }
        finally
        {
            RenderTexture.active = previous;
            UnityEngine.Object.Destroy(texture);
        }
    }
}

[HarmonyPatch]
internal static class MenuBackground_Patches
{
    [HarmonyPostfix]
    [HarmonyPatch(typeof(SaveGameManager), nameof(SaveGameManager.SaveGame))]
    private static void SaveStarted(SaveGameManager.ISaveFile __result)
    {
        if (__result != null)
        {
            SavePictures.Instance?.SaveStarted(__result.DisplayName);
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(FrontEndUI), "Start")]
    private static void FrontEndStarted(FrontEndUI __instance)
    {
        if (!Plugin.MenuBackgroundEnabled)
        {
            return;
        }
        try
        {
            MenuBackgroundView.Show(__instance);
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"[MenuBackground] could not show a picture: {e}");
        }
    }
}
