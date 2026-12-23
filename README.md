# Suito Ride

Suito Ride je aplikace pro Windows pro jízdu po GPX trase na chytrém cyklotrenažéru s Bluetooth FTMS, například Elite Suito. Zobrazuje polohu, rychlost, výkon, kadenci a výškový profil. Při skutečné jízdě upravuje odpor podle sklonu trasy.

![Suito Ride v0.2.18 s ukázkovou GPX trasou, navigačním pohledem a barevným výškovým profilem](docs/suito-ride-map-and-profile.png)

## Stažení a první jízda

1. Na stránce [Releases](https://github.com/Pazout/SuitoRide/releases/latest) stáhni ZIP pro Windows x64, rozbal celý obsah do jedné složky a spusť SuitoRide.exe. ZIP vyžaduje [Microsoft .NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/10.0). Pro mapy je potřeba Microsoft Edge WebView2 Runtime a připojení k internetu. S připojeným vedlejším monitorem se aplikace otevře maximalizovaná na něm. Pokud spouštíš server společné jízdy, doinstaluj na hostitelském počítači také ASP.NET Core Runtime 10 x64.
2. Načti GPX s nadmořskou výškou u každého bodu a jedním souvislým úsekem. Pro vyzkoušení je v repozitáři ukazka.gpx. Katalog zobrazuje trasy z vybrané složky a počty jejich dokončení. GPX se načte hned po výběru v katalogu. Poslední použitý GPX se při spuštění obnoví, pokud je soubor stále dostupný.
3. Ukázkovou jízdu můžeš spustit bez trenažéru. Pro skutečnou jízdu zapni Bluetooth a v dialogu **Trenažér** vyhledej a připoj vybrané zařízení. Aplikace si zapamatuje poslední úspěšně připojený trenažér a při příštím spuštění ho zkusí vyhledat a připojit.
4. Ukázková jízda začne okamžitě. Před skutečnou jízdou se můžeš rozjet. Pětisekundový odpočet začne při rychlosti nad 15 km/h a kladné kadenci. Když rychlost nebo kadence klesne na nulu, vrátíš se k rozjetí. Přípravu lze zrušit klávesou Escape nebo tlačítkem v okně.

Pro aktualizaci z verze 0.3.8 nebo starší nejdřív nainstaluj .NET 10 Desktop Runtime x64, pokud ho ještě nemáš. Pak můžeš aktualizaci spustit přímo z aplikace. Od verze 0.3.9 aplikace ověří runtime před instalací aktualizace.

## Intervalový trénink ERG

V hlavním okně otevři **Intervalový trénink ERG**, nastav FTP a vyber předvolbu z osmi tréninků nebo **Vlastní trénink**. Vlastní plán zadávej po řádcích, například `3:30` a `90 %` nebo `180 W`. FTP a vlastní plán můžeš uložit do svého profilu. Pro uložení samostatné předvolby vyplň **Název tréninku** a klikni na **Uložit nastavení**. Pro start stačí připojit trenažér s ovládáním výkonu přes FTMS a začít šlapat. Po pětisekundovém odpočtu se cíle řídí časem jednotlivých intervalů. Před koncem každého intervalu zazní krátké tiky na 3, 2 a 1. Přechod do dalšího intervalu ohlásí delší tón a konec tréninku vítězný zvuk.

Obrazovka ukazuje plán, skutečný výkon, zbývající čas, kadenci a při připojených senzorech také tep a převod SRAM. Po pěti sekundách bez potvrzeného šlapání se ERG pozastaví. Čas tréninku stojí, dokud nezvolíš **Pokračovat** nebo **Ukončit trénink**. ERG funguje bez GPX a ukládá se do historie jako indoor cyklistika včetně dostupné telemetrie. FIT obsahuje odjeté intervaly jako kola a jejich souhrny v poznámkách ke krokům tréninku. Při odesílání na Stravu se stejný souhrn předvyplní do editovatelného popisu.

Tlačítko **Test FTP…** v dialogu ERG spustí rampový test bez nutnosti zadat odhad FTP. Po pěti minutách rozjetí začíná zátěž kolem 80 W a stoupá po 20 W každou minutu až do 400 W nebo do nižšího limitu trenažéru. Až výkon neudržíš, přestaň šlapat. Test skončí automaticky, jakmile přicházející údaje potvrdí zhruba tři sekundy bez šlapání. Kdykoli ho můžeš ukončit také tlačítkem **Zastavit**. Odhad je 75 % nejlepší naměřené souvislé minuty v rampě. Pokud jsou údaje dostatečné, aplikace nabídne použití výsledku pro další tréninky. **Historie FTP…** v dialogu ERG ukazuje datum, odhad FTP a výkon nejlepší minuty, včetně grafu vývoje. Platný výsledek se uloží k jízdě i při ponechání předchozího FTP. U starších testů bez uloženého výsledku se historie zpětně nedopočítává.

## Mapy a trasy

Hlavní mapa používá výchozí podklad OpenTopoMap s vrstevnicemi. Podklad lze přepnout na OpenStreetMap ovladačem vrstev vlevo dole a aplikace si volbu pamatuje. Navigační panel používá při zapnutých vrstevnicích stejný topografický podklad a při přepnutí se vrací ke stylu Liberty od OpenFreeMap. Oba podklady i navigační pohled MapLibre fungují bez klíče. Přepínač hlavní mapy nabízí **Zobrazit celou trasu** se severem nahoře nebo **Sledovat jezdce** se směrem jízdy nahoře. Navigační panel má vlastní kameru a vždy sleduje polohu a směr jezdce. Volitelně lze zadat vlastní klíč pro statická panoramata Mapy.com, Google Street View (Maps Embed API) nebo Google 3D (Maps JavaScript API). Při zapnutí Google 3D se vlevo zobrazí přehled celé trasy a ve 3D pohledu je vidět ikona silničního cyklisty. Klíče všech tří služeb najdeš v Nastavení. Poskytovatele panoramatu lze změnit u mapy i během jízdy. V Nastavení lze také upravit rozestup panoramat od 10 m (výchozí je 20 m), zobrazit velikost diskové mezipaměti a vyčistit ji. Za jízdy se při rychlosti pod 15 km/h požadují snímky o 2 m častěji a nad 30 km/h o 2 m méně často. Minimální rozestup požadavků je 10 m. Skutečné rozmístění snímků určuje poskytovatel.

Během jízdy přepíná klávesa Tab postupně základní mapu, navigační pohled, Google 3D a panorama. Google 3D a panorama se do přepínání zařadí, jsou-li nastavené.

Při skutečné jízdě se každých pět minut na osm sekund objeví malý souhrn s ujetou vzdáleností, celkovým časem a průměrem rychlosti a výkonu. Po dojetí nebo ručním ukončení zobrazí aplikace průhledný celoobrazovkový souhrn. Zavřeš ho tlačítkem nebo klávesou Esc.

Na výškovém profilu lze vybrat nový začátek a cíl, obrátit směr a uložit vybraný úsek jako nový GPX. Aplikace ukazuje celkové stoupání i klesání a náhled na příštích 50 metrů. Kliknutím na náhled můžeš postupně přepnout dosah na 100, 150, 250 a 500 m. Velký graf při jízdě ukazuje rychlost, tep, kadenci a výkon. Ujetá vzdálenost vychází z rychlosti hlášené trenažérem. Přesnost sklonu závisí na výškových údajích GPX.

### Příprava a úprava GPX

Suito Ride po načtení GPX automaticky vyhladí výšky poslední nastavenou intenzitou. Intenzitu změníš v dialogu **Upravit trasu…**, který otevřeš i dvojklikem na výškový profil. Vyhlazení se do GPX nezapisuje. Při úpravě úseku nebo zmenšení počtu bodů můžeš změněnou trasu ručně uložit jako nový GPX. Tlačítko **WTracks** vedle **Načíst GPX…** otevře webový editor.

1. Otevři GPX ve WTracks a klikni na tabulku statistik pod mapou. Tím zobrazíš výškový profil trasy. [WTracks](https://opoto.github.io/wtracks/)
2. V nabídce **Tools** použij **Compress**, pokud chceš zmenšit GPX odebráním nadbytečných bodů. Pro vyhlazení výškového profilu použij **Smooth** a výsledek zkontroluj v grafu. Suito Ride používá výškový profil k výpočtu sklonu a odporu trenažéru.
3. Upravenou trasu ulož přes **Save → As File** a načti ji do Suito Ride. GPX má mít jeden souvislý úsek a nadmořskou výšku u každého bodu.

Trasu můžeš také vytvořit nebo upravit v gpx.studio či naplánovat v Mapy.com a vyexportovat do GPX. Pro vyhlazení profilu pak soubor otevři ve WTracks a použij **Tools → Smooth**. [gpx.studio](https://gpx.studio/) · [Mapy.com](https://mapy.com/)

## Referenční jízda

Nejprve načti GPX. Tlačítkem **Referenční jízda…** vyber z historie jízdu s GPS záznamem nebo načti FIT s časovými značkami a GPS body. V dialogu lze vybrat i starší formát TCX. Záznam musí pokrývat stejnou trasu či úsek ve stejném směru. Jízda s referencí začíná od startu GPX. Během jízdy údaj **s napřed** nebo **s pozadu** porovnává časy na stejném místě a fialová značka ukazuje, kde by soupeř byl ve stejném čase. Pauzy z referenčního záznamu se započítávají.

## Hrudní pás a elektronické řazení

Přes **Hrudní pás** připojíš snímač s Bluetooth LE Heart Rate Service. Aktuální tep je vidět v přehledu jízdy. Naměřené hodnoty se ukládají do historie skutečné jízdy a do exportu FIT i TCX. Při odesílání na Stravu aplikace používá FIT. Poslední úspěšně připojený pás si aplikace zapamatuje. Při příštím spuštění aplikace se pokusí pás vyhledat a připojit. Uložený hrudní pás a SRAM AXS se hledají po spuštění aplikace až do pěti minut od zahájení skutečné jízdy. Připojená zařízení pak dál posílají údaje. Trenažér se automaticky hledá nejvýš pět minut od spuštění aplikace. Ruční vyhledání nebo připojení zruší automatický pokus pro dané zařízení jen v aktuálním spuštění aplikace.

V **Nastavení → Výpočet kadence…** můžeš zapnout výpočet kadence z Bluetooth čítače Suito a převodu SRAM. Počty zubů zadej v pořadí pozic, které aplikace ukazuje, například `35 48` pro přední pozice 1 a 2. Pro jednopřevodník stačí jedno číslo. Přepočet čítače je nastavitelný a nabízí výchozí hodnotu 24,8, kterou je potřeba ověřit na konkrétním trenažéru. V dialogu uvidíš počet impulzů za minutu. Když chybí čerstvý údaj, platný převod nebo výkon při šlapání, aplikace použije běžnou kadenci z trenažéru.

Dialog **SRAM AXS…** zobrazuje stav baterie zadní přehazovačky, předního přesmykače a obou řadicích pák. Tlačítkem **Zařízení…** u konkrétní součásti otevřeš její výběr. Před vyhledáním ji probuď krátkým stiskem tlačítka AXS. Vpravo jsou údaje o aktuálním předním převodníku a zadním pastorku podle toho, co SRAM AXS poskytuje. U nedostupného údaje je pomlčka. Výběr zařízení se obnoví při příštím spuštění. Pokud použiješ samostatné párování převodu, Windows uloží klíč chráněný pod tvým účtem.

## Složky tras a tréninků

Pod tlačítkem **Složky tras a tréninků…** vybereš složku katalogu GPX a volitelně složku pro automatické ukládání FIT. Po uložení skutečné jízdy do historie aplikace uloží FIT do zvolené složky. Můžeš používat běžné místní složky i složky synchronizované přes Dropbox, OneDrive nebo Google Drive.

Pokud připravuješ trasy na jiném počítači, ulož GPX do synchronizované složky. Na počítači u trenažéru počkej na synchronizaci a klikni na **Obnovit katalog**. Soubory FIT můžeš stejným způsobem zpracovat na druhém počítači. Synchronizaci zajišťuje klient vybrané služby.

## Historie a sdílení

Skutečné jízdy se ukládají do historie. Tlačítkem **Uložit trénink…** vyexportuješ vybranou jízdu jako FIT nebo TCX. Odeslání na Stravu používá FIT typu virtuální cyklistika pro jízdy po trase a indoor cyklistika pro ERG. Po propojení Stravy můžeš v **Historii tréninků** zapnout **Po dokončení automaticky odeslat na Stravu**. Volba je výchozím nastavením vypnutá a platí pro nově dokončené jízdy a platné FTP testy. Jízda odchází s názvem a popisem včetně dostupných intervalů a výsledku FTP. Ve sloupci **Strava** u konkrétní jízdy či FTP testu vidíš stav odeslání pro připojený účet. Potvrzenou aktivitu otevřeš na Stravě, u neúspěšného pokusu lze zvolit **Zkusit znovu…** a u rozpracovaného nahrání **Ověřit stav…**. Pokud výsledek není známý, ověř aktivitu přímo ve Stravě kvůli možné duplicitě. Pro aktivitu nahranou ručně vyber záznam, klikni na **Přiřadit aktivitu na Stravě…** a vlož přímý odkaz nebo ID aktivity. Přiřazení se ukládá místně a ve stejném dialogu ho lze změnit nebo odebrat. FIT obsahuje trasu, výšku a telemetrii, kterou má daná jízda uloženou. U nových jízd přidává i jméno skutečně připojeného Bluetooth trenažéru do pole `device_info`. Ukázkové jízdy se do historie neukládají. Snímek okna se pořídí po ujetí dvou třetin skutečné jízdy po trase nebo po uplynutí dvou třetin plánu ERG. Při uložení FIT do vybrané složky se snímek uloží vedle něj pod stejným názvem s příponou `.png`. V historii ho najdeš přes **Fotky z trasy…**. Obsah mapového panelu závisí na použitém pohledu. Při dojezdu do cíle zazní krátký pokřik.

Před odesláním na Stravu lze upravit název a přidat popis.

Pro společnou jízdu použijte shodnou GPX trasu včetně směru a vybraného úseku. Hostitel může použít přiložený server na portu TCP 5077 v důvěryhodné místní nebo soukromé VPN síti. Ostatní zadají jeho adresu a kód místnosti. Každý jezdec spouští a ovládá vlastní jízdu; v aplikaci vidíte vzájemnou polohu.

### Fotky z trasy z Mapillary

1. V **Nastavení → Klíče pro panoramata a 3D mapy → Mapillary** vlož a ulož svůj **Client Token**. Mapillary je volitelné. Bez tokenu aplikace vyhledávání fotek přeskočí. [Mapillary Developers](https://www.mapillary.com/dashboard/developers)
2. Během skutečné jízdy aplikace na pozadí vyhledá až dvě různé fotky poblíž GPX trasy, jednu krátce po startu a druhou před cílem. Fotky se ukládají k jízdě podle dostupnosti snímků. Při jízdě můžeš mít zapnuté třeba Google 3D nebo navigační pohled.
3. Automatické ukládání vypneš odškrtnutím **Nastavení → Automaticky ukládat fotky z Mapillary**. Ve výchozím stavu je volba zapnutá. Změna platí od příští jízdy a zůstane uložená i po restartu. Client Token můžeš dál používat pro zobrazení pohledu Mapillary.
4. Po jízdě otevři **Historie tréninků**, vyber jízdu a klikni na **Fotky z trasy…** Tlačítko otevře složku s uloženými fotkami. Nové fotky se ukládají jako PNG. Při automatické archivaci nebo ručním exportu FIT se zkopírují vedle FIT pod stejným základem názvu s dodatky `-mapillary-start` a `-mapillary-finish`. Každá fotka uvádí autora, odkaz na originál a licenci. Vedle fotek je i textový přehled zdrojů a licence. Fotky můžeš ručně přiložit k aktivitě na Stravě. [Licence CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/)

## Nastavení a vývoj

V rozbalené nebo starší osobní kopii klikni na **Společná instalace…**. Aplikace nabídne přechod na již nainstalovanou společnou verzi nebo nainstaluje aktuální veřejné vydání do `Program Files\SuitoRide`. Instalaci stačí jednou potvrdit jako správce. Každý účet pak spouští **Suito Ride** ze společného zástupce v nabídce Start.

Ve společné instalaci stačí spustit **Zkontrolovat aktualizace** v jednom účtu. Po potvrzení správcem se aktualizuje stejný program pro všechny účty. Před aktualizací ukonči Suito Ride a jeho server společné jízdy v ostatních účtech. Nastavení, historie a webová data jsou v adresáři `%LOCALAPPDATA%\SuitoRide` pro každý účet Windows. Klíče a přístupové tokeny se ukládají zašifrované pro aktuální účet Windows.

Výchozí jazyk vychází z regionálního formátu Windows. V Nastavení lze ručně vybrat češtinu, angličtinu, němčinu, francouzštinu, španělštinu, japonštinu, polštinu nebo slovenštinu. Ruční volba se použije při příštím spuštění; pro nepodporované regionální formáty se používá angličtina.

Pro vlastní sestavení spusť Sestavit.ps1 s .NET 10 SDK. Aplikace a server se sestaví do složky app. Před sestavením zavři běžící aplikaci.
