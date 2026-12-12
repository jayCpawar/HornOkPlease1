using TMPro;
using UnityEngine;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Shared stylized palette materials, single-batch TMP font reference, shop names,
    /// and landmark titles for Ticket 5B visual blockouts in 02_KalyanLoop.unity.
    /// </summary>
    [CreateAssetMenu(fileName = "KalyanVisualStyle", menuName = "Kalyan Rush/Kalyan Visual Style", order = 12)]
    public sealed class KalyanVisualStyleSO : ScriptableObject
    {
        [Header("Shared Stylized Facade Palette (GPU Instancing = ON)")]
        public Material MatFacadeCream;
        public Material MatFacadeOchre;
        public Material MatFacadeTerracotta;
        public Material MatFacadePastelBlue;
        public Material MatFacadeConcreteGrey;

        [Header("Architectural & Landmark Palette (GPU Instancing = ON)")]
        public Material MatFortBasaltStone;
        public Material MatShopShutterDark;
        public Material MatRoofShedBlue;
        public Material MatSubRoadAsphalt;

        [Header("Signage & Accent Palette (GPU Instancing = ON)")]
        public Material MatSignRed;
        public Material MatSignBlue;
        public Material MatSignGreen;
        public Material MatSignYellow;
        public Material MatAccentSaffron;

        [Header("Single-Batch 3D TextMeshPro Font")]
        public TMP_FontAsset SharedFontAsset;

        [Header("Configurable Hero Gate & Landmark Titles")]
        public string DurgadiTitle = "DURGADI CIRCLE";
        public string ShivajiChowkTitle = "SHIVAJI MAHARAJ CHOWK";
        public string ApmcTitle = "APMC MARKET KALYAN";
        public string FlyoverGantryTitle = "DURGADI CIRCLE  ^  KALYAN WEST";

        [Header("Configurable Local Kalyan Shop Names (Sector 2 & Commercial Fronts)")]
        public string[] ShopNames = CreateDefaultShopNames();

        private void Reset()
        {
            ResetTextDefaults();
        }

        public void ResetTextDefaults()
        {
            DurgadiTitle = "DURGADI CIRCLE";
            ShivajiChowkTitle = "SHIVAJI MAHARAJ CHOWK";
            ApmcTitle = "APMC MARKET KALYAN";
            FlyoverGantryTitle = "DURGADI CIRCLE  ^  KALYAN WEST";
            ShopNames = CreateDefaultShopNames();
        }

        public static string[] CreateDefaultShopNames()
        {
            return new string[]
            {
                "KALYAN MEDICAL",
                "SHREE GANESH SWEETS",
                "SAI ELECTRONICS",
                "BHARAT HARDWARE",
                "APNA KIRANA",
                "CUTTING CHAI",
                "NEW MUMBAI BAKERY",
                "XEROX & STUDIO",
                "MAHARASHTRA AUTO PARTS",
                "SHIVAM JEWELLERS",
                "DURGA DAIRY FARM",
                "SAHYADRI BOOK DEPOT",
                "AMBE VADA PAV",
                "PATEL TEXTILES",
                "KRISHNA CHEMIST",
                "JAI HIND OPTICALS",
                "ROYAL TAILORS",
                "OM GENERAL STORES"
            };
        }
    }
}
