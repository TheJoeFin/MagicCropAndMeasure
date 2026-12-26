namespace MagickCrop.Windows;

internal sealed record HelpSection(string Heading, string[] Points);

internal sealed record HelpTopic(string Title, string Summary, HelpSection[] Sections)
{
    // Screen readers name a list item by this.
    public override string ToString() => Title;

    /// <summary>The how-to guides. Menu names, tool names and keys here must match the workspace.</summary>
    internal static IReadOnlyList<HelpTopic> All { get; } =
    [
        new("The basics",
            "Open a picture, work on it, then save a project or export an image.",
            [
                new("Open something",
                [
                    "Use File > Open (Ctrl+O), paste a copied image (Ctrl+V), or drop a file on the window.",
                    "File > Sample image gives you a photo to practice on. File > Camera takes a new one when a camera is available.",
                    "Each image or project opens in its own tab. Ctrl+Tab moves between tabs.",
                ]),
                new("The usual order",
                [
                    "Straighten or crop the picture first.",
                    "Set the scale if you need real-world units.",
                    "Measure or mark up, then save or export.",
                ]),
                new("Undo safely",
                [
                    "Undo is Ctrl+Z and Redo is Ctrl+Y. Each tab keeps its own history.",
                    "Transform > Reset to original starts over from the picture you opened.",
                ]),
            ]),
        new("Projects, images and recovery",
            "A project can be edited again later. An exported image is a finished picture.",
            [
                new("Save a project",
                [
                    "File > Save project (Ctrl+S) writes a .mcm file with the picture, measurements, markup and scale.",
                    "The project stores the picture as JPEG, so export a PNG if you need to keep transparency.",
                ]),
                new("Export an image",
                [
                    "File > Export image (Ctrl+E) writes PNG, JPEG, BMP, TIFF or WebP.",
                    "Tick Include markup or Include measurements to draw them into the picture. Check these before your first export.",
                ]),
                new("Recovery",
                [
                    "The app keeps recovery copies of unsaved work and offers them after an unexpected close.",
                    "A recovery copy is not a save. Save the project to keep it.",
                ]),
            ]),
        new("Straighten a photo",
            "Turn a page, sign or board photographed at an angle into a square-on image.",
            [
                new("Correct perspective",
                [
                    "Choose Transform > Perspective and pick the shape of the real object, such as US Letter or A4.",
                    "The corners start on the shape the app detects. Drag any that are off. Arrow keys nudge the last corner you grabbed.",
                    "Leave Crop & set scale on to keep only the object. A size with real units also sets the scale.",
                    "Press Enter to apply, or Esc to cancel.",
                ]),
                new("When a flat correction is not enough",
                [
                    "Tri-fold: for a letter with two folds. Place the corner and fold markers.",
                    "Un-warp: for curved pages. Drag the midpoint handles to follow the edges.",
                    "Edge correction: click along a wavy edge to add points.",
                    "Grid straighten: drag grid intersections onto features in the picture.",
                    "Image > Lens correction: for barrel or pincushion distortion from the camera. Do this before measuring.",
                ]),
                new("Size and shape",
                [
                    "Crop (C), Resize, rotate and flip are in the Transform menu.",
                    "Edge extension drags the image edges outward and fills the new space from nearby pixels.",
                ]),
            ]),
        new("Scale and measure",
            "Measurements are in pixels until you tell the app how big something really is.",
            [
                new("Set the scale, using any one of these",
                [
                    "Draw a distance across something of known size, click its label and choose Set Real World Length.",
                    "Choose Measure > Set image scale and type the real width or height.",
                    "Straighten with a real-world size and Crop & set scale turned on.",
                ]),
                new("Measure",
                [
                    "Distance (D): drag between two points.",
                    "Angle (A): drag the first leg, then click to place the second.",
                    "Rectangle (R) and Circle: drag. Polygon: click each corner, then right-click to finish.",
                    "Freehand length measures along a line you draw.",
                    "Horizontal and vertical guides help you line things up.",
                ]),
                new("Change a measurement",
                [
                    "Drag its handles to adjust it.",
                    "Right-click its label to copy the value, change the color or remove it.",
                    "View > Measurements shows the current selection and calibration.",
                ]),
            ]),
        new("Construction lines",
            "Find corners and shapes that are hard to click, such as rounded, torn or hidden ones.",
            [
                new("Find a corner from its edges",
                [
                    "Choose Draw edge from Construction tools and drag along each side of the object.",
                    "The lines extend, and their crossings become the corners, even outside the picture.",
                    "Add point, Connect points, Find boundary point and Select faces build more detailed shapes.",
                ]),
                new("Use the shape",
                [
                    "Open Measure > Construction actions.",
                    "A four-sided shape can seed Perspective, Crop or Un-warp.",
                    "Make Polygon turns a solved shape or selected faces into a measurement.",
                ]),
            ]),
        new("Mark up and whiteboards",
            "Draw and write on top of a picture. Markup is a separate layer from measurements.",
            [
                new("Annotate",
                [
                    "Pen (P), highlighter and eraser draw freehand. Lines, arrows, rectangles, ellipses and text (T) are placed on the picture.",
                    "Select (V) moves or resizes markup, and Delete removes it. Double-click text to edit it.",
                    "The Markup menu changes the style, and hides or clears all markup.",
                ]),
                new("Clean up a whiteboard photo",
                [
                    "Straighten the board first.",
                    "Use Markup > Whiteboard to clean the background, repair tiny stroke gaps, or convert the writing to editable ink.",
                    "Move board content lets you draw around something and drag it elsewhere.",
                ]),
            ]),
        new("Adjust the picture",
            "Improve contrast and color before you measure or export.",
            [
                new("Whole picture or one area",
                [
                    "Image > Adjustments and Image > Effects change the whole picture.",
                    "Turn on Local area first to change only the region you frame.",
                    "The white point and black point pickers set levels from a spot you click.",
                    "View > Histogram shows how the tones are spread. Image > Effects > Threshold makes pure black and white.",
                ]),
            ]),
        new("Find your way around",
            "Menus run commands, the left rail picks a tool, and the strip above the picture shows its options.",
            [
                new("Zoom and pan",
                [
                    "Scroll to zoom, or pinch on a touch screen.",
                    "Drag with the middle button, or use Pan (H), to move around.",
                    "Ctrl+0 fits the picture and Ctrl+1 shows it at actual size.",
                ]),
                new("Arrange the workspace",
                [
                    "View > Show tool labels switches the rail between names and icons.",
                    "Drag the Measure, Navigator and Histogram panes to move, float or hide them.",
                    "View > Reset workspace puts the panes back.",
                ]),
            ]),
        new("Keyboard shortcuts",
            "Single letters work when you are not typing in a box.",
            [
                new("Files",
                [
                    "Ctrl+O open, Ctrl+V paste, Ctrl+C copy image",
                    "Ctrl+S save project, Ctrl+Shift+S save as, Ctrl+E export",
                    "Ctrl+W close tab, Ctrl+Shift+W close all, Ctrl+Tab next tab",
                ]),
                new("Tools",
                [
                    "H pan, C crop, D distance, A angle, R rectangle",
                    "P pen, T text, V select markup",
                    "Enter apply, Esc cancel",
                ]),
                new("Editing and view",
                [
                    "Ctrl+Z undo, Ctrl+Y or Ctrl+Shift+Z redo",
                    "Arrows nudge a corner handle; Shift moves further, Ctrl moves finer",
                    "Ctrl+0 fit, Ctrl+1 actual size, F1 how-to guides",
                ]),
            ]),
    ];
}
