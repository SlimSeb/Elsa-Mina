#!/bin/bash
# RELEASE_VERSION (X.Y.Z) stamps the assemblies: deploy.yml reads it from the release/vX.Y.Z tag it deploys.
# Without it, the build keeps Directory.Build.props's development version.
export BUILD_PROPERTIES=""
if [[ -n "${RELEASE_VERSION:-}" ]]; then
  export BUILD_PROPERTIES="-p:Version=${RELEASE_VERSION}"
fi
export CONFIGURATION=Release
export RUNTIME_ID=linux-x64
