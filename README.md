<p align="center">
  <img width="128" align="center" src=Images\Iconv3.png>
</p>
<h1 align="center">
  Magick Crop & Measure
</h1>
<p align="center">
  Correct perspective distortion in photos with ImageMagick.
</p>
<p align="center">
  <a href="https://apps.microsoft.com/detail/9pf6zx8rj8q2?cid=MagickCropGitHub" target="_blank">
    <img src="Images/storeBadge.png" width="200" alt="Store link" />
  </a>
</p>

![The welcome experience in MagickCrop 1.5](Images/Welcome1.5.png)

Using ImageMagick to via to correct perspective distortion in images.
![A piece of paper on a table in need of correction](Images/Transform1.5.png)

After the perspective distortion has been removed you can use the measure tools!
![Measure Tools on the corrected image of a piece of paper](Images/Measure.png)

## V2 workspace refresh

The [v2 roadmap](docs/v2/README.md) covers the ribbon, multi-document editor, and dockable panes. It includes the shared architecture and a checklist for each implementation milestone.

## Powered by Image Magick, Magick.NET, and OpenCV

- **Magick.NET** - Image processing and transformation
  - GitHub: https://github.com/dlemstra/Magick.NET
  - Nuget: https://www.nuget.org/packages?q=magick.net
- **Emgu.CV** - Computer vision and shape detection
  - Website: http://www.emgu.com/
  - Nuget: https://www.nuget.org/packages/Emgu.CV

This is a simple app which does a few things.

- Open an image
- **Auto-detect rectangular shapes** using OpenCV (new!)
- Align to the 4 corners of the rectangular subject (manually or automatically)
- Set the Aspect Ratio with the drop down
- Save the image which will square the opened image per the selected aspect ratio
- Crop the image
- Resize the image to remove stretch
- Drag one or more image edges outward and fill the added space from nearby pixels
- Adjust color and contrast
- Measure distance and angle

If you like this app you'll probably enjoy some of my other apps: [JoeFinApps.com](https://www.JoeFinApps.com)
