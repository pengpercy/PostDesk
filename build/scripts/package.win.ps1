Remove-Item -Path build\PostDesk\*.pdb -Force -ErrorAction SilentlyContinue

Compress-Archive -Path build\PostDesk -DestinationPath "build\PostDesk_${env:VERSION}.${env:RUNTIME}.zip" -Force
