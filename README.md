# Conrad Sensor

Petit moniteur Windows de températures, volontairement ciblé sur la machine Conrad :

- Intel Core i5-9600KF
- NVIDIA GeForce RTX 2060 SUPER
- MSI Z390-A PRO

L’application reprend le langage visuel compact de Codex Meter. Elle affiche la température CPU, le cœur CPU le plus chaud, les six cœurs, la température GPU et quelques indicateurs de contexte (charge, ventilateur et puissance GPU).

## Interface

- Le bouton `⚙` ouvre les paramètres.
- Le bouton `▣` active une vue dockée compacte avec uniquement CPU, GPU et ventilateur GPU.
- La fermeture masque l’application dans la zone de notification ; le menu du tray permet d’ouvrir directement la vue complète, la vue dockée ou les paramètres.
- Les températures sont actualisées silencieusement : aucun timestamp ou message de rafraîchissement ne change en permanence à l’écran.
- Les paramètres donnent aussi accès au ventilateur GPU et à la cible thermique via l’interface locale de MSI Afterburner.

Les paramètres permettent de choisir un intervalle de 1, 2 ou 5 secondes, le comportement au démarrage, le coin de la vue dockée, son mode toujours au premier plan et le lancement avec Windows. Ils sont sauvegardés localement dans `%LOCALAPPDATA%\ConradSensor\settings.json`.

### Refroidissement GPU

Cette fonction est volontairement adaptée à la RTX 2060 SUPER installée :

- ventilateur manuel : `38–100 %`, avec retour au mode `Auto` ;
- cible thermique : `65–88 °C` ;
- application uniquement après clic sur `Appliquer au GPU`.

Conrad Sensor démarre MSI Afterburner réduit si nécessaire. Afterburner doit rester actif pour appliquer les contrôles. La limite basse de `65 °C` est celle exposée par le VBIOS/pilote de cette carte : l’application la respecte et ne tente pas de contourner le firmware.

## Lancer en développement

```powershell
dotnet run --project .\src\ConradSensor\ConradSensor.csproj
```

Les températures CPU viennent du flux local read-only de MSI Center ; les données GPU viennent de LibreHardwareMonitor/NVAPI. Les contrôles GPU utilisent la mémoire partagée du SDK MSI Afterburner installé localement. Aucun driver supplémentaire ni élévation administrateur n’est nécessaire sur cette machine.

## Vérifier

```powershell
dotnet build .\ConradSensor.slnx --configuration Release
dotnet run --project .\tests\ConradSensor.Tests\ConradSensor.Tests.csproj --configuration Release
```

Le test matériel interroge les capteurs réels :

```powershell
dotnet run --project .\tests\ConradSensor.Tests\ConradSensor.Tests.csproj --configuration Release -- --hardware
```

## Publier

```powershell
& .\scripts\publish.ps1
```

L’exécutable autonome est généré dans `artifacts\win-x64`.
