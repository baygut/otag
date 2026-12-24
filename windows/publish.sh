#!/bin/sh
# Makes the build for testers: a folder with everything in it, .NET included. Works on a Mac, Linux and Windows (Git Bash).
set -e
cd "$(dirname "$0")"
rm -rf artifacts/Otag
dotnet publish Otag.Win -c Release -r win-x64 --self-contained -o artifacts/Otag
cp TESTING.md artifacts/Otag/
echo "Done: artifacts/Otag. Zip the folder and start Otag.exe on the PC."
