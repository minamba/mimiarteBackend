namespace Mimiarte.Api.ViewModels
{
    /// <summary>Cadrage d'une image pour un type d'écran : point de focus (en %) et zoom.</summary>
    public class FrameViewModel
    {
        public double X { get; set; } = 50;      // 0 = bord gauche, 100 = bord droit
        public double Y { get; set; } = 50;      // 0 = haut, 100 = bas
        public double Zoom { get; set; } = 1;    // 1 = taille normale, jusqu'à 4
    }

    /// <summary>Cadrages séparés : l'image n'est pas découpée de la même façon sur ordinateur et sur téléphone.</summary>
    public class FramingViewModel
    {
        public FrameViewModel Desktop { get; set; } = new();
        public FrameViewModel Mobile { get; set; } = new();
    }
}
