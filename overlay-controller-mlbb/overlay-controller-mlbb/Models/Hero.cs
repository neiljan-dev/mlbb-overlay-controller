namespace MlbbOverlay.Models;
public class Hero
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public HeroRole Role { get; set; } = HeroRole.Unassigned;

    public string? IconFile { get; set; }
    public string? PickFrame { get; set; }
    public string? SplashFrame { get; set; }
    public string? BanFrame { get; set; }
    public string? SplashFile { get; set; }
    public string? FullBodyFile { get; set; }

    public string SplashStatus => string.IsNullOrEmpty(SplashFile) ? "Missing" : "Available";
    public string FullBodyStatus => string.IsNullOrEmpty(FullBodyFile) ? "Missing" : "Available";
}
