using Godot;

// Player settings: kept in user://settings.cfg, applied at startup and whenever they change.
public static class Settings
{
    const string File = "user://settings.cfg";

    public static bool Fullscreen;
    public static float RenderScale = 1, UiScale = 1, Volume = 0.8f;
    public static readonly Company Company = new(); // the player's company, remembered for the next new game

    public static void Load()
    {
        var f = new ConfigFile();
        if (f.Load(File) == Error.Ok)
        {
            // The file is hand-editable, so clamp everything read from it.
            Fullscreen = (bool)f.GetValue("video", "fullscreen", false);
            RenderScale = Mathf.Clamp((float)f.GetValue("video", "render_scale", 1f), 0.25f, 1f);
            UiScale = Mathf.Clamp((float)f.GetValue("video", "ui_scale", 1f), 0.5f, 2f);
            Volume = Mathf.Clamp((float)f.GetValue("audio", "volume", 0.8f), 0f, 1f);
            var name = ((string)f.GetValue("company", "name", Company.Name)).Trim();
            if (name.Length is > 0 and <= Company.MaxName) Company.Name = name;
            Company.Shape = Mathf.Clamp((int)f.GetValue("company", "shape", 0), 0, Company.Shapes - 1);
            Company.Color = Mathf.Clamp((int)f.GetValue("company", "color", 0), 0, Company.Colors - 1);
            Company.Mark = Mathf.Clamp((int)f.GetValue("company", "mark", 0), 0, Company.Marks - 1);
        }

        Apply();
    }

    public static void Save()
    {
        var f = new ConfigFile();
        f.SetValue("video", "fullscreen", Fullscreen);
        f.SetValue("video", "render_scale", RenderScale);
        f.SetValue("video", "ui_scale", UiScale);
        f.SetValue("audio", "volume", Volume);
        f.SetValue("company", "name", Company.Name);
        f.SetValue("company", "shape", Company.Shape);
        f.SetValue("company", "color", Company.Color);
        f.SetValue("company", "mark", Company.Mark);
        f.Save(File);
    }

    public static void Apply()
    {
        var mode = Fullscreen ? DisplayServer.WindowMode.Fullscreen : DisplayServer.WindowMode.Windowed;
        if (DisplayServer.WindowGetMode() != mode) DisplayServer.WindowSetMode(mode);
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        root.Scaling3DScale = RenderScale;
        root.ContentScaleFactor = UiScale;
        AudioServer.SetBusVolumeDb(0, Mathf.LinearToDb(Volume));
    }
}