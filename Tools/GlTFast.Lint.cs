using System;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace GLTFast.Materials;

// Signatures for the portable lint build when the Unity package has yet to be compiled.
internal interface IMaterialGenerator { }

internal class UniversalRPMaterialGenerator : IMaterialGenerator
{
    public UniversalRPMaterialGenerator(UniversalRenderPipelineAsset renderPipelineAsset) =>
        throw new NotSupportedException();

    protected virtual Shader FindShader(string shaderName) => throw new NotSupportedException();
}
