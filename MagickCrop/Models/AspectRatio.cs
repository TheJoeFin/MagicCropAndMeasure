namespace MagickCrop;

public enum AspectRatio
{
    Original = 0,
    Square = 1,
    LetterPortrait = 2,
    LetterLandscape = 3,
    A4Portrait = 4,
    A4Landscape = 5,
    UsDollarBillPortrait = 6,
    UsDollarBillLandscape = 7,
    Custom = 8,
    PhotoLandscape3By2 = 9,
    PhotoPortrait2By3 = 10,
    ClassicLandscape4By3 = 11,
    ClassicPortrait3By4 = 12,
    WidescreenLandscape16By9 = 13,
    WidescreenPortrait9By16 = 14,
    /// <summary>A listed size generated from <see cref="Models.AspectRatioCatalog"/>, identified by its ID.</summary>
    Preset = 15,
}
