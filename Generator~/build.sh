#!/bin/bash
# Builds Runtime/Generator/RiseOnUIGenerator.dll with the Roslyn compiler Unity ships, against netstandard 2.0 and
# Microsoft.CodeAnalysis 4.3, which Unity's manual asks source generators to use. Run after editing the generator.
set -e
cd "$(dirname "$0")"
UNITY="${UNITY:-C:/Program Files/Unity/Hub/Editor/6000.7.0f1/Editor}"
NUGET="${NUGET:-${NUGET_PACKAGES:-$HOME/.nuget/packages}}"
mkdir -p ../Runtime/Generator
"$UNITY/Data/DotNetSdk/dotnet.exe" exec "$UNITY/Data/DotNetSdk/sdk/10.0.303/Roslyn/bincore/csc.dll" \
  -nologo -nostdlib -noconfig -target:library -optimize+ -deterministic -langversion:9 \
  -out:../Runtime/Generator/RiseOnUIGenerator.dll \
  -reference:"$NUGET/netstandard.library/2.0.3/build/netstandard2.0/ref/netstandard.dll" \
  -reference:"$NUGET/microsoft.codeanalysis.common/4.3.0/lib/netstandard2.0/Microsoft.CodeAnalysis.dll" \
  -reference:"$NUGET/microsoft.codeanalysis.csharp/4.3.0/lib/netstandard2.0/Microsoft.CodeAnalysis.CSharp.dll" \
  -reference:"$NUGET/system.collections.immutable/6.0.0/lib/netstandard2.0/System.Collections.Immutable.dll" \
  -reference:"$NUGET/microsoft.codeanalysis.workspaces.common/4.3.0/lib/netstandard2.0/Microsoft.CodeAnalysis.Workspaces.dll" \
  -reference:"$NUGET/system.composition.attributedmodel/6.0.0/lib/netstandard2.0/System.Composition.AttributedModel.dll" \
  -pathmap:"$(pwd)=/_/UI/Generator~" \
  RiseOnUIGenerator.cs UIAnalyzer.cs UIOwnershipCodeFix.cs ../Editor/UIGroupNames.cs
