using System.Windows;

namespace MlbbOverlay.Views;

public partial class AboutWindow : Window
{
    private sealed record Faq(string Question, string Answer);
    private sealed record Topic(string Title, params Faq[] Questions);

    public AboutWindow()
    {
        InitializeComponent();
#if CLIENT
        EditionLabel.Text = "MLBB Controller Overlay · Broadcast edition";
#else
        EditionLabel.Text = "MLBB Controller Overlay · Design x Animation edition";
#endif
        Topics.ItemsSource = new Topic[]
        {
            new("About the app",
                new("Who is the creator of this app?", "Neiljan created MLBB Controller Overlay under the name Neiljan Studio."),
                new("What does the app do?", "It puts match graphics on an MLBB broadcast. The designer builds the graphics in the Admin edition, and the broadcast operator uses the Client edition to update them during a match."),
                new("What is an .mlbbpack file?", "It bundles overlay designs and their graphics into one file. The Admin edition signs the pack when exporting it so the Client edition can verify its publisher.")),
#if CLIENT
            new("Overlay packs",
                new("How do I install the pack I received?", "Open Overlay packs, choose Import signed pack, and select the .mlbbpack file you received. You can also drop the file onto the pack library."),
                new("What happens if I import an updated pack?", "If a design already exists, the app asks whether to keep or replace it. Choose replace to use the updated graphics, or keep to retain your installed version."),
                new("Why was my pack rejected?", "Check that you selected the .mlbbpack file sent by your designer. If signature verification fails, ask the designer for a fresh signed export. Editing the pack after export invalidates its signature."),
                new("Can I edit the designs or animations?", "The design editor is available in the Admin edition. Ask your designer to make the change and send you an updated signed pack.")),
            new("Running a match",
                new("How do I start a match?", "Open Match, enter a different name for each team, choose the series, then select Open match controls."),
                new("Where do I add heroes and make picks or bans?", "Use Heroes to manage hero names and artwork. In the match controls, choose a pick or ban slot to open the hero picker."),
                new("Where can I find keyboard shortcuts?", "Open Settings in the match controls and look under Keyboard shortcuts."),
                new("How do I clear graphics from the broadcast?", "Use Hide all in the match controls. Choose Restore when you want the persistent graphics back.")),
#else
            new("Designs and animation",
                new("How do I create or edit an overlay?", "Choose New overlay in the library to start a design. To change an existing one, select it and choose Open editor. Press Ctrl+S to save your work."),
                new("What is the difference between persistent and timed overlays?", "A persistent graphic stays on screen until you hide it. A timed graphic plays for its configured duration, which suits announcements or match events."),
                new("How can I preview an animation?", "Preview it in the editor while adjusting the design. Play in OBS saves the design and sends it to the broadcast output. Turn on Sample data if you want example match details."),
                new("How do I share my designs with clients?", "Save your designs, return to the library, and choose Export pack. The signed .mlbbpack includes all saved designs and their referenced assets. Send it to your client to import in Overlay packs.")),
#endif
            new("OBS setup and troubleshooting",
                new("How do I show the overlay in OBS?", "On the same PC, open Connections → Browser source and copy the URL. In OBS, add a Browser source to your scene, paste the URL, and set the size to 1920 × 1080. Place it above the gameplay source and keep the controller open."),
                new("How do I check that OBS can see the overlay?", "Open Connections → Output test and choose Show 3-second test. Watch the OBS preview for the test graphic. This test also appears on air if the scene is live."),
                new("Why is the browser source blank?", "Run the output test first. If the test stays blank, check that the browser source is visible in the active scene and uses the current URL in Connections. After changing the server port, restart the app and copy the new URL into OBS."),
                new("How do I connect OBS WebSocket?", "In OBS, open Tools → WebSocket Server Settings and enable the server. In the app, open Connections → OBS WebSocket, enter the matching host, port and password, then choose Save and connect. The browser source displays the graphics separately."))
        };
    }
}
