using System;
using UnityEngine;

namespace OpenCity.EditorTools
{
    public static partial class Ci
    {
        public static void BuildTwoWheelAssets()
        {
            Debug.Log("[ci] start BuildTwoWheelAssets");
            try
            {
                TwoWheel.TwoWheelAssetBuilder.Build();
                Exit(0);
            }
            catch (Exception exception)
            {
                Debug.LogError($"[ci] BuildTwoWheelAssets failed: {exception}");
                Exit(1);
            }
        }
    }
}
