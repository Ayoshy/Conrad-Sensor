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
- Les paramètres donnent accès au ventilateur GPU et à la cible thermique via le pilote NVIDIA, sans MSI Afterburner.
- Le bouton flamme des vues complète et dockée active le mode Canicule : ventilateur à `100 %` et cible thermique au minimum matériel.

Les paramètres permettent de choisir un intervalle de 1, 2 ou 5 secondes, le comportement au démarrage, le coin de la vue dockée, son mode toujours au premier plan et le lancement avec Windows. Ils sont sauvegardés localement dans `%LOCALAPPDATA%\ConradSensor\settings.json`.

### Refroidissement GPU natif

Cette fonction est adaptée à la RTX 2060 SUPER installée et utilise directement les capacités du pilote NVIDIA :

- ventilateur manuel : `38–100 %`, avec retour au mode `Auto` ;
- cible thermique : `65–88 °C` ;
- application uniquement après clic sur `Appliquer au GPU` ;
- détection dynamique des plages réellement exposées par le matériel.

Les valeurs sont bornées avant chaque écriture. Sur le pilote NVIDIA actuel, les deux écritures nécessitent une confirmation Windows : Conrad Sensor démarre donc un helper élevé au premier clic sur `Appliquer au GPU`, puis le conserve uniquement pendant la session. Le helper applique les réglages vérifiés et, si l’application se ferme ou perd la connexion, remet le ventilateur en mode `Auto` et restaure la cible thermique d’origine.

Le mode Canicule est un toggle : un second clic sur la flamme restaure le mode du ventilateur et la cible thermique présents avant son activation. Les deux boutons restent synchronisés et affichent un état orange quand le mode est actif.

MSI Afterburner et tout driver supplémentaire restent inutiles.

## Lancer en développement

```powershell
dotnet run --project .\src\ConradSensor\ConradSensor.csproj
```

Les températures CPU viennent du flux local read-only de MSI Center ; les données et contrôles GPU viennent de LibreHardwareMonitor/NVAPI. MSI Afterburner n’est ni requis ni lancé par Conrad Sensor.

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
