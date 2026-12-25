using TinyLib.UI;

namespace TinyWander
{
  /// <summary>TinyWander's pages in TinyLib's Guide Book.</summary>
  internal static class Guide
  {
    private const string Mod = "TinyWander";

    public static void Register()
    {
      TinyUI.AddGuidePage(Mod, "Walking your farm",
        "You are your farm's first little guy. Walk around and the camera follows you.\n\n" +
        "KEYS (by default)\n" +
        "- WASD or arrow keys: walk\n" +
        "- Shift (hold): run\n" +
        "- T (hold): water\n" +
        "- Space (hold): plant or harvest\n\n" +
        "Change them in Settings, under Controls. The C button on the TinyT menu opens Settings.\n\n" +
        "Your little guy no longer takes jobs. Your other workers carry on as normal.\n\n" +
        "To get the normal camera and your worker back, press Turn walking off in the TinyT menu, or type /wander off in the console.", "Sun Hat");

      TinyUI.AddGuidePage(Mod, "Working by hand",
        "You can only work on tiles near you: up to 2 tiles away in every direction. Walk closer to reach more. Menus work from anywhere.\n\n" +
        "WATER\n" +
        "Point at a tile and hold the water key until the bar over your head fills. Keep holding and move the mouse to water more tiles.\n\n" +
        "PLANT\n" +
        "Place a seed as usual, then hold the plant key while you stand on it or point at it.\n\n" +
        "HARVEST\n" +
        "Hold the same key on a ripe plant.\n\n" +
        "PICK UP\n" +
        "Walk over dropped items to put them in storage.", "Carrot");

      TinyUI.AddGuidePage(Mod, "Walking with friends",
        "With TinyMultiplayer, everyone walks their own little guy, with their name above it.\n\n" +
        "The host is the farm's first little guy. Friends who join each get an extra one.\n\n" +
        "Everyone needs TinyWander to see each other walk. A friend without it can still play normally.", "Top Hat");
    }
  }
}
