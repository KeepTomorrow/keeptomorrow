import type { Email, Locale, Platform, Recipient } from "./email";

export type ExtraLocale = Exclude<Locale, "en" | "de" | "da" | "ru">;

export interface ExtraEmailContext {
  confirmUrl: string;
  stopUrl: string;
  date: (ms: number) => string;
}

const capFirst = (s: string) => s[0].toUpperCase() + s.slice(1);

const slavicPlural = (n: number, one: string, few: string, many: string) => {
  const abs = Math.abs(n);
  const mod10 = abs % 10;
  const mod100 = abs % 100;
  if (mod10 === 1 && mod100 !== 11) return `${n} ${one}`;
  if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) return `${n} ${few}`;
  return `${n} ${many}`;
};

const csPlural = (n: number, one: string, few: string, many: string) => {
  const abs = Math.abs(n);
  if (abs === 1) return `${n} ${one}`;
  if (abs >= 2 && abs <= 4) return `${n} ${few}`;
  return `${n} ${many}`;
};

const plPlural = (n: number, one: string, few: string, many: string) => {
  const abs = Math.abs(n);
  if (abs === 1) return `${n} ${one}`;
  const mod10 = abs % 10;
  const mod100 = abs % 100;
  if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) return `${n} ${few}`;
  return `${n} ${many}`;
};

interface LocaleSpec {
  greeting: string;
  kind: (p: Platform) => string;
  deviceOf: (to: Recipient, p: Platform) => string;
  stopLine: (url: string) => string;
  confirmSubject: string;
  confirmBody: (k: string, url: string) => string[];
  unlockSubject: string;
  unlockBody: (dev: string, k: string, days: number, readyDate: string) => string[];
  removedSubject: string;
  removedBody: (dev: string) => string[];
  stoppedSubject: string;
  stoppedBody: (dev: string) => string[];
  offSubject: string;
  offBody: (dev: string, hours: number) => string[];
  offAlertsSubject: string;
  offAlertsBody: (dev: string, url: string) => string[];
}

const SPECS: Record<ExtraLocale, LocaleSpec> = {
  es: {
    greeting: "Hola,",
    kind: (p) => (p === "android" ? "teléfono" : p === "ios" ? "iPhone o iPad" : p === "macos" ? "Mac" : "ordenador"),
    deviceOf: (to, p) => {
      const k = SPECS.es.kind(p);
      return to.name ? `el ${k} de ${to.name}` : `el ${k} del que eres persona de confianza`;
    },
    stopLine: (url) => `Para dejar de recibir estos correos: ${url}`,
    confirmSubject: "Alguien te ha pedido ser su persona de confianza",
    confirmBody: (k, url) => [
      `Alguien está configurando KeepTomorrow, una herramienta de autoexclusión que bloquea sitios de apuestas en su ${k}, y te ha pedido ser su persona de confianza.`,
      `Si aceptas, solo te escribiremos sobre el bloqueo: cuando se solicite un desbloqueo, cuando se retire el bloqueo, cuando su ${k} deje de reportarse y cuando la protección haya estado desactivada durante horas. Nunca sobre lo que navega.`,
      `Para aceptar, abre este enlace:\n${url}`,
      "Por su privacidad, este correo no indica quién es. ¿No lo esperabas? Simplemente ignóralo y borraremos tu dirección en un plazo de 7 días.",
    ],
    unlockSubject: "Se ha solicitado un desbloqueo",
    unlockBody: (dev, k, days, d) => [
      `Se ha solicitado un desbloqueo en ${dev}. ` +
        (days > 0
          ? `Se desbloqueará sin tu PIN el ${d}, tras una espera de ${days} ${days === 1 ? "día" : "días"}.`
          : "El periodo de espera ha terminado, así que ya puede desbloquearse sin tu PIN."),
      `No puedes detenerlo desde aquí, pero ahora lo sabes y quizá quieras hablarlo. La solicitud todavía puede cancelarse en el ${k}.`,
    ],
    removedSubject: "Se ha retirado el bloqueo",
    removedBody: (dev) => [
      `El bloqueo de KeepTomorrow en ${dev} se ha retirado. No recibirás más correos sobre este bloqueo y hemos borrado tu dirección.`,
    ],
    stoppedSubject: "Se han detenido los reportes",
    stoppedBody: (dev) => [
      `${capFirst(dev)} lleva unos 2 días sin reportarse a KeepTomorrow. Puede estar simplemente apagado o sin conexión, o haberse restablecido, lo que retira el bloqueo.`,
      "Quizá quieras preguntar por ello. Solo volveremos a escribirte por esto si vuelve a reportarse y después se detiene de nuevo. Si pasan 90 días sin reportes, borraremos el registro y tu dirección.",
    ],
    offSubject: "La protección estuvo desactivada",
    offBody: (dev, h) => [
      `La protección de KeepTomorrow en ${dev} estuvo desactivada aproximadamente ${h} ${h === 1 ? "hora" : "horas"} desde el último reporte. Durante ese tiempo los sitios de apuestas no estuvieron bloqueados.`,
      "Puede haberse desactivado manualmente o deberse a un motivo inocente, como otra app VPN o un modo de ahorro de batería. Quizá quieras preguntar.",
    ],
    offAlertsSubject: "Novedad: aviso por correo cuando la protección está desactivada",
    offAlertsBody: (dev, url) => [
      `KeepTomorrow ahora también puede avisarte cuando la protección en ${dev} haya estado desactivada más de unas 6 horas, por ejemplo si se desactivó.`,
      `Si también quieres recibir estos correos, acéptalo aquí:\n${url}`,
      "Si no, no tienes que hacer nada. Seguirás recibiendo solo los correos que aceptaste antes.",
    ],
  },

  fr: {
    greeting: "Bonjour,",
    kind: (p) => (p === "android" ? "téléphone" : p === "ios" ? "iPhone ou iPad" : p === "macos" ? "Mac" : "ordinateur"),
    deviceOf: (to, p) => {
      const k = SPECS.fr.kind(p);
      const art = p === "android" || p === "macos" ? `le ${k}` : `l’${k}`;
      return to.name ? `${art} de ${to.name}` : `${art} pour lequel vous êtes personne de confiance`;
    },
    stopLine: (url) => `Pour arrêter ces e-mails : ${url}`,
    confirmSubject: "Quelqu’un vous a demandé d’être sa personne de confiance",
    confirmBody: (k, url) => [
      `Quelqu’un configure KeepTomorrow, un outil d’auto-exclusion qui bloque les sites de jeux d’argent sur son ${k}, et vous a demandé d’être sa personne de confiance.`,
      `Si vous acceptez, nous vous écrirons uniquement au sujet du verrou : lorsqu’un déverrouillage est demandé, lorsque le verrou est retiré, lorsque son ${k} cesse de se signaler et lorsque sa protection a été désactivée pendant plusieurs heures. Jamais sur sa navigation.`,
      `Pour accepter, ouvrez ce lien :\n${url}`,
      "Pour préserver sa vie privée, cet e-mail ne précise pas son identité. Vous ne l’attendiez pas ? Ignorez-le simplement et nous supprimerons votre adresse sous 7 jours.",
    ],
    unlockSubject: "Un déverrouillage a été demandé",
    unlockBody: (dev, k, days, d) => [
      `Un déverrouillage a été demandé sur ${dev}. ` +
        (days > 0
          ? `Il se déverrouillera sans votre code PIN le ${d}, après un délai de ${days} ${days === 1 ? "jour" : "jours"}.`
          : "Le délai d’attente est écoulé ; le déverrouillage sans votre code PIN est désormais possible."),
      `Vous ne pouvez pas l’arrêter d’ici, mais vous êtes prévenu et pouvez en discuter. La demande peut encore être annulée sur le ${k}.`,
    ],
    removedSubject: "Le verrou a été retiré",
    removedBody: (dev) => [
      `Le verrou KeepTomorrow sur ${dev} a été retiré. Vous ne recevrez plus d’e-mails à ce sujet et nous avons supprimé votre adresse.`,
    ],
    stoppedSubject: "Les vérifications ont cessé",
    stoppedBody: (dev) => [
      `${capFirst(dev)} ne s’est plus signalé à KeepTomorrow depuis environ 2 jours. L’appareil est peut-être simplement éteint ou hors ligne, ou il a été réinitialisé, ce qui retire le verrou.`,
      "Vous souhaiterez peut-être prendre des nouvelles. Nous ne vous écrirons de nouveau à ce sujet que s’il se signale à nouveau puis s’arrête. Sans signe pendant 90 jours, nous supprimons son enregistrement et votre adresse.",
    ],
    offSubject: "La protection était désactivée",
    offBody: (dev, h) => [
      `La protection KeepTomorrow sur ${dev} a été désactivée pendant environ ${h} ${h === 1 ? "heure" : "heures"} depuis sa dernière vérification. Les sites de jeux d’argent n’étaient pas bloqués pendant ce temps.`,
      "Elle a peut-être été désactivée, ou cela peut avoir une cause bénigne comme une autre application VPN ou un économiseur de batterie. Vous souhaiterez peut-être vérifier.",
    ],
    offAlertsSubject: "Nouveau : un e-mail lorsque la protection est désactivée",
    offAlertsBody: (dev, url) => [
      `KeepTomorrow peut désormais aussi vous prévenir lorsque la protection sur ${dev} est restée désactivée plus d’environ 6 heures, par exemple si elle a été coupée.`,
      `Si vous souhaitez aussi recevoir ces e-mails, confirmez ici :\n${url}`,
      "Sinon, vous n’avez rien à faire. Vous continuerez à recevoir uniquement les e-mails déjà acceptés.",
    ],
  },

  it: {
    greeting: "Ciao,",
    kind: (p) => (p === "android" ? "telefono" : p === "ios" ? "iPhone o iPad" : p === "macos" ? "Mac" : "computer"),
    deviceOf: (to, p) => {
      const k = SPECS.it.kind(p);
      const art = p === "ios" ? `l’${k}` : `il ${k}`;
      return to.name ? `${art} di ${to.name}` : `${art} per cui sei la persona di fiducia`;
    },
    stopLine: (url) => `Per interrompere queste email: ${url}`,
    confirmSubject: "Qualcuno ti ha chiesto di essere la sua persona di fiducia",
    confirmBody: (k, url) => [
      `Qualcuno sta configurando KeepTomorrow, uno strumento di autoesclusione che blocca i siti di gioco d’azzardo sul proprio ${k}, e ti ha chiesto di essere la sua persona di fiducia.`,
      `Se accetti, ti scriveremo solo riguardo al blocco: quando viene richiesto uno sblocco, quando il blocco viene rimosso, quando il suo ${k} smette di inviare verifiche e quando la protezione resta disattivata per ore. Mai su ciò che visita.`,
      `Per accettare, apri questo link:\n${url}`,
      "Per la sua privacy, questa email non indica chi è. Non te la aspettavi? Ignorala e cancelleremo il tuo indirizzo entro 7 giorni.",
    ],
    unlockSubject: "È stato richiesto uno sblocco",
    unlockBody: (dev, k, days, d) => [
      `È stato richiesto uno sblocco su ${dev}. ` +
        (days > 0
          ? `Si sbloccherà senza il tuo PIN il ${d}, dopo un’attesa di ${days} ${days === 1 ? "giorno" : "giorni"}.`
          : "Il periodo di attesa è terminato, quindi ora può essere sbloccato senza il tuo PIN."),
      `Non puoi fermarlo da qui, ma ora lo sai e puoi parlarne. La richiesta può ancora essere annullata sul ${k}.`,
    ],
    removedSubject: "Il blocco è stato rimosso",
    removedBody: (dev) => [
      `Il blocco KeepTomorrow su ${dev} è stato rimosso. Non riceverai altre email a riguardo e abbiamo cancellato il tuo indirizzo.`,
    ],
    stoppedSubject: "Le verifiche si sono interrotte",
    stoppedBody: (dev) => [
      `${capFirst(dev)} non invia verifiche a KeepTomorrow da circa 2 giorni. Potrebbe essere semplicemente spento o offline, oppure essere stato ripristinato, rimuovendo il blocco.`,
      "Potresti voler chiedere notizie. Ti scriveremo di nuovo per questo solo se riprende le verifiche e poi si ferma ancora. Dopo 90 giorni senza verifiche, cancelliamo il record e il tuo indirizzo.",
    ],
    offSubject: "La protezione era disattivata",
    offBody: (dev, h) => [
      `La protezione di KeepTomorrow su ${dev} è rimasta disattivata per circa ${h} ${h === 1 ? "ora" : "ore"} dall’ultima verifica. In quel periodo i siti di gioco d’azzardo non erano bloccati.`,
      "Potrebbe essere stata disattivata oppure esserci un motivo innocuo, come un’altra app VPN o il risparmio energetico. Potresti voler verificare.",
    ],
    offAlertsSubject: "Novità: un’email quando la protezione è disattivata",
    offAlertsBody: (dev, url) => [
      `KeepTomorrow ora può anche avvisarti quando la protezione su ${dev} resta disattivata per più di circa 6 ore, ad esempio perché è stata spenta.`,
      `Se desideri ricevere anche queste email, conferma qui:\n${url}`,
      "Altrimenti non devi fare nulla. Continuerai a ricevere solo le email che hai già accettato.",
    ],
  },

  pt: {
    greeting: "Olá,",
    kind: (p) => (p === "android" ? "telemóvel" : p === "ios" ? "iPhone ou iPad" : p === "macos" ? "Mac" : "computador"),
    deviceOf: (to, p) => {
      const k = SPECS.pt.kind(p);
      return to.name ? `o ${k} de ${to.name}` : `o ${k} do qual você é a pessoa de confiança`;
    },
    stopLine: (url) => `Para parar estes e-mails: ${url}`,
    confirmSubject: "Alguém pediu para você ser a pessoa de confiança",
    confirmBody: (k, url) => [
      `Alguém está configurando o KeepTomorrow, uma ferramenta de autoexclusão que bloqueia sites de apostas no seu ${k}, e pediu para você ser a pessoa de confiança.`,
      `Se você aceitar, enviaremos e-mails apenas sobre o bloqueio: quando for pedido um desbloqueio, quando o bloqueio for removido, quando o ${k} deixar de enviar sinais de atividade e quando a proteção ficar desativada por horas. Nunca sobre o histórico de navegação.`,
      `Para aceitar, abra este link:\n${url}`,
      "Pela privacidade da pessoa, este e-mail não diz quem ela é. Não esperava isto? Basta ignorar e apagaremos o seu endereço em até 7 dias.",
    ],
    unlockSubject: "Foi pedido um desbloqueio",
    unlockBody: (dev, k, days, d) => [
      `Foi pedido um desbloqueio em ${dev}. ` +
        (days > 0
          ? `Será desbloqueado sem o seu PIN em ${d}, após uma espera de ${days} ${days === 1 ? "dia" : "dias"}.`
          : "O período de espera terminou, pelo que já pode ser desbloqueado sem o seu PIN."),
      `Não é possível impedir por aqui, mas agora você sabe e pode conversar sobre o assunto. O pedido ainda pode ser cancelado no ${k}.`,
    ],
    removedSubject: "O bloqueio foi removido",
    removedBody: (dev) => [
      `O bloqueio do KeepTomorrow em ${dev} foi removido. Você não receberá mais e-mails sobre este bloqueio e apagámos o seu endereço.`,
    ],
    stoppedSubject: "Os sinais de atividade pararam",
    stoppedBody: (dev) => [
      `${capFirst(dev)} não envia sinais ao KeepTomorrow há cerca de 2 dias. Pode estar apenas desligado ou sem internet, ou pode ter sido reposto, o que remove o bloqueio.`,
      "Talvez queira perguntar se está tudo bem. Só voltaremos a enviar e-mail sobre isto se o dispositivo voltar a comunicar e parar novamente. Após 90 dias sem sinais, apagamos o registo e o seu endereço.",
    ],
    offSubject: "A proteção esteve desativada",
    offBody: (dev, h) => [
      `A proteção do KeepTomorrow em ${dev} esteve desativada por cerca de ${h} ${h === 1 ? "hora" : "horas"} desde o último sinal. Durante esse tempo, sites de apostas não estiveram bloqueados.`,
      "Pode ter sido desligada ou haver um motivo simples, como outra app VPN ou modo de poupança de bateria. Talvez queira confirmar.",
    ],
    offAlertsSubject: "Novidade: um e-mail quando a proteção fica desativada",
    offAlertsBody: (dev, url) => [
      `O KeepTomorrow agora também pode avisar você quando a proteção em ${dev} ficar desativada por mais de cerca de 6 horas, por exemplo por ter sido desligada.`,
      `Se também quiser receber estes e-mails, confirme aqui:\n${url}`,
      "Caso contrário, não precisa fazer nada. Continuará a receber apenas os e-mails que já aceitou.",
    ],
  },

  nl: {
    greeting: "Hallo,",
    kind: (p) => (p === "android" ? "telefoon" : p === "ios" ? "iPhone of iPad" : p === "macos" ? "Mac" : "computer"),
    deviceOf: (to, p) => {
      const k = SPECS.nl.kind(p);
      return to.name ? `de ${k} van ${to.name}` : `de ${k} waarvoor jij vertrouwenspersoon bent`;
    },
    stopLine: (url) => `Om deze e-mails stop te zetten: ${url}`,
    confirmSubject: "Iemand heeft je gevraagd als vertrouwenspersoon",
    confirmBody: (k, url) => [
      `Iemand stelt KeepTomorrow in, een zelfuitsluitingstool die goksites op hun ${k} blokkeert, en heeft jou als vertrouwenspersoon opgegeven.`,
      `Als je akkoord gaat, mailen we je alleen over de vergrendeling: wanneer een ontgrendeling wordt aangevraagd, wanneer de vergrendeling wordt verwijderd, wanneer hun ${k} geen check-in meer stuurt en wanneer de bescherming urenlang uit stond. Nooit over wat er wordt bezocht.`,
      `Open deze link om akkoord te gaan:\n${url}`,
      "Voor hun privacy staat in deze e-mail geen naam. Niet verwacht? Negeer dit bericht gerust, dan verwijderen we je adres binnen 7 dagen.",
    ],
    unlockSubject: "Er is een ontgrendeling aangevraagd",
    unlockBody: (dev, k, days, d) => [
      `Er is een ontgrendeling aangevraagd op ${dev}. ` +
        (days > 0
          ? `Deze opent zonder jouw PIN op ${d}, na een wachttijd van ${days} ${days === 1 ? "dag" : "dagen"}.`
          : "De wachttijd is voorbij, dus ontgrendelen zonder jouw PIN is nu mogelijk."),
      `Je kunt dit hier niet stoppen, maar nu weet je ervan en kun je het gesprek aangaan. Het verzoek kan op de ${k} nog worden geannuleerd.`,
    ],
    removedSubject: "De vergrendeling is verwijderd",
    removedBody: (dev) => [
      `De KeepTomorrow-vergrendeling op ${dev} is verwijderd. Je ontvangt hierover geen e-mails meer en we hebben je adres verwijderd.`,
    ],
    stoppedSubject: "Check-ins zijn gestopt",
    stoppedBody: (dev) => [
      `${capFirst(dev)} heeft zich al ongeveer 2 dagen niet bij KeepTomorrow gemeld. Het apparaat staat misschien gewoon uit of offline, of is teruggezet naar fabrieksinstellingen, waardoor de vergrendeling vervalt.`,
      "Misschien wil je even navraag doen. We mailen je hierover pas weer als het apparaat zich weer meldt en daarna opnieuw stopt. Na 90 dagen zonder melding verwijderen we de registratie en je adres.",
    ],
    offSubject: "De bescherming stond uit",
    offBody: (dev, h) => [
      `De bescherming van KeepTomorrow op ${dev} stond sinds de laatste check-in ongeveer ${h} uur uit. Tijdens die tijd werden goksites niet geblokkeerd.`,
      "Die is mogelijk uitgeschakeld, of er is een onschuldige reden zoals een andere VPN-app of batterijbesparing. Misschien wil je even navragen.",
    ],
    offAlertsSubject: "Nieuw: een e-mail wanneer de bescherming uit staat",
    offAlertsBody: (dev, url) => [
      `KeepTomorrow kan je nu ook mailen wanneer de bescherming op ${dev} langer dan ongeveer 6 uur uit stond, bijvoorbeeld omdat die werd uitgeschakeld.`,
      `Wil je deze e-mails ook ontvangen, ga dan hier akkoord:\n${url}`,
      "Zo niet, dan hoef je niets te doen. Je blijft alleen de e-mails ontvangen waar je eerder mee instemde.",
    ],
  },

  sv: {
    greeting: "Hej,",
    kind: (p) => (p === "android" ? "telefon" : p === "ios" ? "iPhone eller iPad" : p === "macos" ? "Mac" : "dator"),
    deviceOf: (to, p) => {
      const k = SPECS.sv.kind(p);
      const def = p === "android" ? "telefonen" : p === "ios" ? "iPhonen eller iPaden" : p === "macos" ? "Macen" : "datorn";
      if (!to.name) return `${def} som du är betrodd person för`;
      const poss = /[sxz]$/i.test(to.name) ? to.name : `${to.name}s`;
      return `${poss} ${k}`;
    },
    stopLine: (url) => `För att stoppa dessa mejl: ${url}`,
    confirmSubject: "Någon bad dig att vara deras betrodda person",
    confirmBody: (k, url) => [
      `Någon ställer in KeepTomorrow, ett självavstängningsverktyg som blockerar spelsidor på sin ${k}, och bad dig att vara deras betrodda person.`,
      `Om du samtycker mejlar vi dig bara om låset: när upplåsning begärs, när låset tas bort, när deras ${k} slutar checka in och när skyddet har varit avstängt i flera timmar. Aldrig om vad de surfar på.`,
      `Öppna den här länken för att samtycka:\n${url}`,
      "Av hänsyn till deras integritet står inget namn i det här mejlet. Väntade du dig inte det? Ignorera det bara så raderar vi din adress inom 7 dagar.",
    ],
    unlockSubject: "En upplåsning har begärts",
    unlockBody: (dev, k, days, d) => [
      `En upplåsning har begärts på ${dev}. ` +
        (days > 0
          ? `Den låses upp utan din PIN-kod den ${d}, efter ${days} ${days === 1 ? "dags" : "dagars"} väntetid.`
          : "Väntetiden är över, så den kan låsas upp utan din PIN-kod nu."),
      `Du kan inte stoppa det härifrån, men nu vet du och kan prata om det. Begäran kan fortfarande avbrytas på enheten (${k}).`,
    ],
    removedSubject: "Låset har tagits bort",
    removedBody: (dev) => [
      `KeepTomorrow-låset på ${dev} har tagits bort. Du får inga fler mejl om det och vi har raderat din adress.`,
    ],
    stoppedSubject: "Incheckningar har slutat",
    stoppedBody: (dev) => [
      `${capFirst(dev)} har inte checkat in hos KeepTomorrow på ungefär 2 dagar. Enheten kan helt enkelt vara avstängd eller offline, eller ha återställts, vilket tar bort låset.`,
      "Du kanske vill fråga hur det är. Vi mejlar dig bara om detta igen om den checkar in och sedan slutar igen. Om den inte checkar in på 90 dagar raderar vi posten och din adress.",
    ],
    offSubject: "Skyddet var avstängt",
    offBody: (dev, h) => [
      `KeepTomorrows skydd på ${dev} var avstängt i ungefär ${h} ${h === 1 ? "timme" : "timmar"} sedan senaste incheckningen. Spelsidor blockerades inte under den tiden.`,
      "Det kan ha stängts av, eller så finns en harmlös orsak som en annan VPN-app eller batterisparläge. Du kanske vill fråga om det.",
    ],
    offAlertsSubject: "Nytt: ett mejl när skyddet är avstängt",
    offAlertsBody: (dev, url) => [
      `KeepTomorrow kan nu också meddela dig när skyddet på ${dev} har varit avstängt i mer än ungefär 6 timmar, till exempel om det stängts av.`,
      `Om du också vill få dessa mejl, samtyck här:\n${url}`,
      "Annars behöver du inte göra något. Du fortsätter få bara de mejl du tidigare samtyckt till.",
    ],
  },

  nb: {
    greeting: "Hei,",
    kind: (p) => (p === "android" ? "telefon" : p === "ios" ? "iPhone eller iPad" : p === "macos" ? "Mac" : "datamaskin"),
    deviceOf: (to, p) => {
      const k = SPECS.nb.kind(p);
      const def = p === "android" ? "telefonen" : p === "ios" ? "iPhonen eller iPaden" : p === "macos" ? "Macen" : "datamaskinen";
      if (!to.name) return `${def} du er betrodd person for`;
      const poss = /[sxz]$/i.test(to.name) ? `${to.name}’` : `${to.name}s`;
      return `${poss} ${k}`;
    },
    stopLine: (url) => `For å stoppe disse e-postene: ${url}`,
    confirmSubject: "Noen ba deg om å være sin betrodde person",
    confirmBody: (k, url) => [
      `Noen setter opp KeepTomorrow, et selvekskluderingsverktøy som blokkerer pengespillsider på sin ${k}, og ba deg om å være sin betrodde person.`,
      `Hvis du samtykker, sender vi deg bare e-post om låsen: når det bes om opplåsing, når låsen fjernes, når enheten (${k}) slutter å sjekke inn, og når beskyttelsen har vært slått av i flere timer. Aldri om hva som besøkes.`,
      `Åpne denne lenken for å samtykke:\n${url}`,
      "Av hensyn til personvernet står det ikke noe navn i denne e-posten. Ventet du den ikke? Bare ignorer den, så sletter vi adressen din innen 7 dager.",
    ],
    unlockSubject: "Det ble bedt om opplåsing",
    unlockBody: (dev, k, days, d) => [
      `Det ble bedt om opplåsing på ${dev}. ` +
        (days > 0
          ? `Den låses opp uten din PIN-kode ${d}, etter ${days} ${days === 1 ? "dags" : "dagers"} ventetid.`
          : "Ventetiden er over, så den kan låses opp uten din PIN-kode nå."),
      `Du kan ikke stoppe det herfra, men nå vet du det og kan ta en prat om det. Forespørselen kan fortsatt avbrytes på enheten (${k}).`,
    ],
    removedSubject: "Låsen ble fjernet",
    removedBody: (dev) => [
      `KeepTomorrow-låsen på ${dev} ble fjernet. Du får ikke flere e-poster om den, og vi har slettet adressen din.`,
    ],
    stoppedSubject: "Innsjekkinger har stoppet",
    stoppedBody: (dev) => [
      `${capFirst(dev)} har ikke sjekket inn hos KeepTomorrow på omtrent 2 dager. Den kan bare være slått av eller frakoblet, eller den kan ha blitt tilbakestilt, noe som fjerner låsen.`,
      "Kanskje du vil spørre om det. Vi sender deg bare e-post om dette igjen hvis den sjekker inn og så stopper igjen. Hvis den ikke sjekker inn på 90 dager, sletter vi registreringen og adressen din.",
    ],
    offSubject: "Beskyttelsen var slått av",
    offBody: (dev, h) => [
      `KeepTomorrows beskyttelse på ${dev} var slått av i omtrent ${h} ${h === 1 ? "time" : "timer"} siden forrige innsjekking. Pengespillsider var ikke blokkert i den perioden.`,
      "Den kan ha blitt slått av, eller det kan ha en uskyldig grunn som en annen VPN-app eller strømsparing. Kanskje du vil spørre om det.",
    ],
    offAlertsSubject: "Nytt: en e-post når beskyttelsen er slått av",
    offAlertsBody: (dev, url) => [
      `KeepTomorrow kan nå også gi deg beskjed når beskyttelsen på ${dev} har vært slått av i mer enn omtrent 6 timer, for eksempel fordi den ble slått av.`,
      `Hvis du også ønsker disse e-postene, samtykk her:\n${url}`,
      "Hvis ikke trenger du ikke gjøre noe. Du vil fortsatt bare få e-postene du samtykket til tidligere.",
    ],
  },

  fi: {
    greeting: "Hei,",
    kind: (p) => (p === "android" ? "puhelimella" : p === "ios" ? "iPhonella tai iPadilla" : p === "macos" ? "Macilla" : "tietokoneella"),
    deviceOf: (to, p) => {
      const k = p === "android" ? "puhelin" : p === "ios" ? "iPhone tai iPad" : p === "macos" ? "Mac" : "tietokone";
      return to.name ? `${to.name}: ${k}` : `laite (${k}), jonka luottohenkilö olet`;
    },
    stopLine: (url) => `Lopeta nämä sähköpostit: ${url}`,
    confirmSubject: "Joku pyysi sinua luottohenkilökseen",
    confirmBody: (k, url) => [
      `Joku ottaa käyttöön KeepTomorrow-palvelun, omaehtoisen estotyökalun, joka estää rahapelisivustot hänen ${k}, ja pyysi sinua luottohenkilökseen.`,
      "Jos hyväksyt, lähetämme sähköpostia vain lukituksesta: kun lukituksen poistoa pyydetään, kun lukitus poistetaan, kun laite lakkaa ottamasta yhteyttä ja kun suojaus on ollut pois päältä useita tunteja. Emme koskaan selaushistoriasta.",
      `Hyväksy avaamalla tämä linkki:\n${url}`,
      "Yksityisyyden vuoksi tämä viesti ei kerro, kenestä on kyse. Etkö odottanut tätä? Voit vain jättää viestin huomiotta, ja poistamme osoitteesi 7 päivän kuluessa.",
    ],
    unlockSubject: "Lukituksen poistoa pyydettiin",
    unlockBody: (dev, _k, days, d) => [
      `Lukituksen poistoa pyydettiin laitteella (${dev}). ` +
        (days > 0
          ? `Lukitus avautuu ilman PIN-koodiasi ${d}, ${days} päivän odotusajan jälkeen.`
          : "Odotusaika on päättynyt, joten lukitus voidaan nyt poistaa ilman PIN-koodiasi."),
      "Et voi pysäyttää tätä täältä, mutta nyt tiedät asiasta ja voit keskustella siitä. Pyynnön voi yhä perua itse laitteella.",
    ],
    removedSubject: "Lukitus poistettiin",
    removedBody: (dev) => [
      `KeepTomorrow-lukitus poistettiin laitteelta (${dev}). Et saa tästä enää sähköposteja, ja olemme poistaneet osoitteesi.`,
    ],
    stoppedSubject: "Yhteydenotot keskeytyivät",
    stoppedBody: (dev) => [
      `Laite (${dev}) ei ole ottanut yhteyttä KeepTomorrow-palveluun noin 2 päivään. Se voi olla vain sammutettuna tai ilman verkkoyhteyttä, tai se on saatettu palauttaa tehdasasetuksiin, mikä poistaa lukituksen.`,
      "Voit halutessasi kysyä asiasta. Lähetämme tästä uuden viestin vain, jos laite ottaa taas yhteyttä ja lakkaa sitten uudelleen. Jos yhteyttä ei tule 90 päivään, poistamme tiedot ja osoitteesi.",
    ],
    offSubject: "Suojaus oli pois päältä",
    offBody: (dev, h) => [
      `KeepTomorrow-suojaus laitteella (${dev}) oli pois päältä noin ${h} ${h === 1 ? "tunnin" : "tuntia"} edellisen yhteydenoton jälkeen. Rahapelisivustoja ei estetty tuona aikana.`,
      "Se on saatettu kytkeä pois päältä, tai syy voi olla harmiton, kuten toinen VPN-sovellus tai virransäästötila. Voit halutessasi kysyä asiasta.",
    ],
    offAlertsSubject: "Uutta: sähköposti kun suojaus on pois päältä",
    offAlertsBody: (dev, url) => [
      `KeepTomorrow voi nyt myös ilmoittaa sinulle, jos suojaus laitteella (${dev}) on ollut pois päältä yli noin 6 tuntia, esimerkiksi koska se kytkettiin pois.`,
      `Jos haluat myös nämä sähköpostit, hyväksy tästä:\n${url}`,
      "Muuten sinun ei tarvitse tehdä mitään. Saat edelleen vain aiemmin hyväksymäsi sähköpostit.",
    ],
  },

  pl: {
    greeting: "Cześć,",
    kind: (p) => (p === "android" ? "telefonie" : p === "ios" ? "iPhonie lub iPadzie" : p === "macos" ? "Macu" : "komputerze"),
    deviceOf: (to, p) => {
      const k = SPECS.pl.kind(p);
      return to.name ? `${k} użytkownika ${to.name}` : `${k}, dla którego jesteś zaufaną osobą`;
    },
    stopLine: (url) => `Aby zrezygnować z tych wiadomości: ${url}`,
    confirmSubject: "Ktoś poprosił Cię o bycie zaufaną osobą",
    confirmBody: (k, url) => [
      `Ktoś konfiguruje KeepTomorrow, narzędzie samowykluczenia blokujące strony hazardowe na swoim ${k}, i poprosił Cię o bycie zaufaną osobą.`,
      "Jeśli się zgodzisz, będziemy wysyłać wiadomości wyłącznie o blokadzie: przy prośbie o odblokowanie, przy usunięciu blokady, gdy urządzenie przestanie się meldować oraz gdy ochrona będzie wyłączona przez kilka godzin. Nigdy o odwiedzanych stronach.",
      `Aby wyrazić zgodę, otwórz ten link:\n${url}`,
      "Dla zachowania prywatności w tej wiadomości nie podajemy imienia. Nie spodziewałeś się jej? Po prostu ją zignoruj, a usuniemy Twój adres w ciągu 7 dni.",
    ],
    unlockSubject: "Zgłoszono prośbę o odblokowanie",
    unlockBody: (dev, k, days, d) => [
      `Na ${dev} zgłoszono prośbę o odblokowanie. ` +
        (days > 0
          ? `Odblokowanie bez Twojego kodu PIN nastąpi ${d}, po okresie oczekiwania (${plPlural(days, "dzień", "dni", "dni")}).`
          : "Okres oczekiwania minął, więc urządzenie można już odblokować bez Twojego kodu PIN."),
      `Nie możesz tego stąd zatrzymać, ale teraz o tym wiesz i możesz porozmawiać. Prośbę nadal można anulować na ${k}.`,
    ],
    removedSubject: "Blokada została usunięta",
    removedBody: (dev) => [
      `Blokada KeepTomorrow na ${dev} została usunięta. Nie otrzymasz już więcej wiadomości na jej temat, a Twój adres został usunięty.`,
    ],
    stoppedSubject: "Zatrzymano zgłoszenia statusu",
    stoppedBody: (dev) => [
      `Urządzenie (${dev}) nie wysłało zgłoszenia do KeepTomorrow od około 2 dni. Może być po prostu wyłączone lub offline, albo zostało zresetowane, co usuwa blokadę.`,
      "Warto zapytać, czy wszystko w porządku. Napiszemy o tym ponownie tylko wtedy, gdy urządzenie znowu się zamelduje, a potem ponownie przestanie. Po 90 dniach bez zgłoszeń usuniemy wpis oraz Twój adres.",
    ],
    offSubject: "Ochrona była wyłączona",
    offBody: (dev, h) => [
      `Ochrona KeepTomorrow na ${dev} była wyłączona przez około ${plPlural(h, "godzinę", "godziny", "godzin")} od ostatniego zgłoszenia. W tym czasie strony hazardowe nie były blokowane.`,
      "Mogła zostać wyłączona ręcznie albo z niegroźnego powodu, takiego jak inna aplikacja VPN lub tryb oszczędzania baterii. Warto zapytać.",
    ],
    offAlertsSubject: "Nowość: e-mail, gdy ochrona jest wyłączona",
    offAlertsBody: (dev, url) => [
      `KeepTomorrow może teraz także powiadamiać Cię, gdy ochrona na ${dev} była wyłączona dłużej niż około 6 godzin, na przykład z powodu jej wyłączenia.`,
      `Jeśli chcesz otrzymywać również te wiadomości, potwierdź tutaj:\n${url}`,
      "Jeśli nie, nie musisz nic robić. Będziesz otrzymywać wyłącznie wiadomości, na które wcześniej wyrażono zgodę.",
    ],
  },

  cs: {
    greeting: "Dobrý den,",
    kind: (p) => (p === "android" ? "telefonu" : p === "ios" ? "iPhonu nebo iPadu" : p === "macos" ? "Macu" : "počítači"),
    deviceOf: (to, p) => {
      const k = SPECS.cs.kind(p);
      return to.name ? `${k} uživatele ${to.name}` : `${k}, pro který jste důvěryhodnou osobou`;
    },
    stopLine: (url) => `Chcete-li tyto e-maily zastavit: ${url}`,
    confirmSubject: "Někdo vás požádal, abyste byli důvěryhodnou osobou",
    confirmBody: (k, url) => [
      `Někdo nastavuje KeepTomorrow, nástroj pro sebevyloučení, který blokuje hazardní stránky na jeho ${k}, a požádal vás, abyste byli důvěryhodnou osobou.`,
      "Pokud souhlasíte, budeme vám psát jen o zámku: při žádosti o odemknutí, při odstranění zámku, když se zařízení přestane hlásit a když byla ochrana několik hodin vypnutá. Nikdy o tom, co si prohlíží.",
      `Pro udělení souhlasu otevřete tento odkaz:\n${url}`,
      "Kvůli soukromí v tomto e-mailu není uvedeno jméno. Nečekali jste ho? Jednoduše ho ignorujte a vaši adresu do 7 dnů smažeme.",
    ],
    unlockSubject: "Byla podána žádost o odemknutí",
    unlockBody: (dev, k, days, d) => [
      `Na ${dev} byla podána žádost o odemknutí. ` +
        (days > 0
          ? `Bez vašeho kódu PIN se odemkne ${d}, po čekací době (${csPlural(days, "den", "dny", "dnů")}).`
          : "Čekací doba skončila, takže zařízení lze nyní odemknout bez vašeho kódu PIN."),
      `Odsud to nelze zastavit, ale nyní o tom víte a můžete si o tom promluvit. Žádost lze stále zrušit na ${k}.`,
    ],
    removedSubject: "Zámek byl odstraněn",
    removedBody: (dev) => [
      `Zámek KeepTomorrow na ${dev} byl odstraněn. Další e-maily k němu již nedostanete a vaši adresu jsme smazali.`,
    ],
    stoppedSubject: "Hlášení stavu se zastavila",
    stoppedBody: (dev) => [
      `Zařízení (${dev}) se přibližně 2 dny neohlásilo službě KeepTomorrow. Může být jen vypnuté nebo offline, případně mohlo být resetováno, čímž se zámek odstraní.`,
      "Možná se budete chtít zeptat, zda je vše v pořádku. Znovu vám o tom napíšeme jen tehdy, pokud se zařízení opět ohlásí a pak znovu přestane. Pokud se neohlásí 90 dnů, smažeme záznam i vaši adresu.",
    ],
    offSubject: "Ochrana byla vypnutá",
    offBody: (dev, h) => [
      `Ochrana KeepTomorrow na ${dev} byla od posledního hlášení vypnutá přibližně ${csPlural(h, "hodinu", "hodiny", "hodin")}. Během této doby nebyly hazardní stránky blokovány.`,
      "Mohla být vypnuta ručně, nebo může jít o neškodný důvod, jako je jiná aplikace VPN či úspora baterie. Možná se budete chtít zeptat.",
    ],
    offAlertsSubject: "Novinka: e-mail při vypnuté ochraně",
    offAlertsBody: (dev, url) => [
      `KeepTomorrow vám nyní může také dát vědět, když byla ochrana na ${dev} vypnutá déle než přibližně 6 hodin, například proto, že byla vypnuta.`,
      `Pokud chcete dostávat i tyto e-maily, potvrďte zde:\n${url}`,
      "Pokud ne, nemusíte nic dělat. Nadále budete dostávat jen e-maily, se kterými jste souhlasili dříve.",
    ],
  },

  tr: {
    greeting: "Merhaba,",
    kind: (p) => (p === "android" ? "telefonunda" : p === "ios" ? "iPhone veya iPad cihazında" : p === "macos" ? "Mac cihazında" : "bilgisayarında"),
    deviceOf: (to, p) => {
      const k = p === "android" ? "telefon" : p === "ios" ? "iPhone veya iPad" : p === "macos" ? "Mac" : "bilgisayar";
      return to.name ? `${to.name} (${k})` : `güvenilen kişi olduğunuz ${k}`;
    },
    stopLine: (url) => `Bu e-postaları durdurmak için: ${url}`,
    confirmSubject: "Biri sizden güvenilen kişi olmanızı istedi",
    confirmBody: (k, url) => [
      `Biri, ${k} kumar sitelerini engelleyen bir kendi kendini dışlama aracı olan KeepTomorrow'u kuruyor ve sizden güvenilen kişi olmanızı istedi.`,
      "Kabul ederseniz size yalnızca kilit hakkında e-posta göndeririz: kilit açma istendiğinde, kilit kaldırıldığında, cihaz durum bildirimi göndermeyi durdurduğunda ve koruma saatlerce kapalı kaldığında. Ziyaret edilen siteler asla gönderilmez.",
      `Kabul etmek için bu bağlantıyı açın:\n${url}`,
      "Gizlilik nedeniyle bu e-postada isim yer almaz. Bunu beklemiyor muydunuz? Sadece yok sayın, adresinizi 7 gün içinde silelim.",
    ],
    unlockSubject: "Kilit açma talebinde bulunuldu",
    unlockBody: (dev, _k, days, d) => [
      `${dev} için kilit açma talebinde bulunuldu. ` +
        (days > 0
          ? `${days} günlük bekleme süresinin ardından ${d} tarihinde PIN'iniz olmadan açılacak.`
          : "Bekleme süresi doldu, bu nedenle artık PIN'iniz olmadan açılabilir."),
      "Bunu buradan durduramazsınız ama artık haberdarsınız ve konuşmak isteyebilirsiniz. Talep cihaz üzerinden hâlâ iptal edilebilir.",
    ],
    removedSubject: "Kilit kaldırıldı",
    removedBody: (dev) => [
      `${dev} üzerindeki KeepTomorrow kilidi kaldırıldı. Bununla ilgili başka e-posta almayacaksınız ve adresinizi sildik.`,
    ],
    stoppedSubject: "Durum bildirimleri durdu",
    stoppedBody: (dev) => [
      `${dev} yaklaşık 2 gündür KeepTomorrow'a durum bildirimi göndermedi. Cihaz sadece kapalı veya çevrimdışı olabilir ya da kilidi kaldıran bir sıfırlama yapılmış olabilir.`,
      "Bunu sormak isteyebilirsiniz. Bu konuda yalnızca cihaz tekrar bildirim gönderip ardından yeniden durursa e-posta atarız. 90 gün bildirim gelmezse kaydı ve adresinizi sileriz.",
    ],
    offSubject: "Koruma kapalıydı",
    offBody: (dev, h) => [
      `${dev} üzerindeki KeepTomorrow koruması son durum bildiriminden bu yana yaklaşık ${h} saat kapalı kaldı. Bu süre boyunca kumar siteleri engellenmedi.`,
      "Kapatılmış olabilir ya da başka bir VPN uygulaması veya pil tasarrufu gibi zararsız bir nedeni olabilir. Kontrol etmek isteyebilirsiniz.",
    ],
    offAlertsSubject: "Yeni: koruma kapalı kaldığında e-posta bildirimi",
    offAlertsBody: (dev, url) => [
      `KeepTomorrow artık ${dev} üzerindeki koruma yaklaşık 6 saatten uzun süre kapalı kaldığında da size haber verebilir.`,
      `Bu e-postaları da almak istiyorsanız buradan onaylayın:\n${url}`,
      "İstemiyorsanız bir şey yapmanıza gerek yok. Yalnızca daha önce onayladığınız e-postaları almaya devam edersiniz.",
    ],
  },

  uk: {
    greeting: "Вітаємо,",
    kind: (p) => (p === "android" ? "телефоні" : p === "ios" ? "iPhone або iPad" : p === "macos" ? "Mac" : "комп’ютері"),
    deviceOf: (to, p) => {
      const k = SPECS.uk.kind(p);
      return to.name ? `${k} користувача ${to.name}` : `${k}, для якого ви є довіреною особою`;
    },
    stopLine: (url) => `Щоб зупинити ці листи: ${url}`,
    confirmSubject: "Вас попросили стати довіреною особою",
    confirmBody: (k, url) => [
      `Хтось налаштовує KeepTomorrow, інструмент самообмеження, що блокує гральні сайти на його ${k}, і вказав вас як довірену особу.`,
      "Якщо ви погодитеся, ми писатимемо лише про блокування: при запиті розблокування, при знятті блокування, якщо пристрій перестане виходити на зв’язок і якщо захист був вимкнений кілька годин. Жодних даних про відвідані сайти.",
      `Щоб підтвердити згоду, відкрийте це посилання:\n${url}`,
      "Заради приватності в цьому листі не зазначено імені. Не очікували такого листа? Просто проігноруйте його, і ми видалимо вашу адресу протягом 7 днів.",
    ],
    unlockSubject: "Надійшов запит на розблокування",
    unlockBody: (dev, k, days, d) => [
      `На ${dev} надійшов запит на розблокування. ` +
        (days > 0
          ? `Воно відкриється без вашого PIN-коду ${d}, після очікування (${slavicPlural(days, "день", "дні", "днів")}).`
          : "Період очікування завершився, тому розблокування без вашого PIN-коду вже доступне."),
      `Зупинити це звідси неможливо, але тепер ви знаєте й можете поговорити про це. Запит усе ще можна скасувати на ${k}.`,
    ],
    removedSubject: "Блокування знято",
    removedBody: (dev) => [
      `Блокування KeepTomorrow на ${dev} було знято. Ви більше не отримуватимете листів про нього, і ми видалили вашу адресу.`,
    ],
    stoppedSubject: "Перевірки зв’язку припинилися",
    stoppedBody: (dev) => [
      `Пристрій (на ${dev}) не виходив на зв’язок із KeepTomorrow близько 2 днів. Можливо, він просто вимкнений або без інтернету, або його скинули, що знімає блокування.`,
      "Можливо, варто уточнити, чи все гаразд. Ми знову напишемо про це лише тоді, коли пристрій вийде на зв’язок і знову пропаде. Якщо зв’язку не буде 90 днів, ми видалимо запис і вашу адресу.",
    ],
    offSubject: "Захист був вимкнений",
    offBody: (dev, h) => [
      `Захист KeepTomorrow на ${dev} був вимкнений приблизно ${slavicPlural(h, "годину", "години", "годин")} з моменту останньої перевірки. У цей час гральні сайти не блокувалися.`,
      "Його могли вимкнути вручну, або причина нешкідлива, наприклад інший VPN-застосунок чи режим енергозбереження. Можливо, варто уточнити.",
    ],
    offAlertsSubject: "Нове: лист при вимкненні захисту",
    offAlertsBody: (dev, url) => [
      `Тепер KeepTomorrow може також повідомляти вас, якщо захист на ${dev} був вимкнений довше ніж приблизно 6 годин, наприклад через ручне вимкнення.`,
      `Якщо ви хочете отримувати й такі листи, підтвердіть згоду тут:\n${url}`,
      "Якщо ні, нічого робити не потрібно. Ви й надалі отримуватимете лише ті листи, на які погодилися раніше.",
    ],
  },
};

const wrap = (greeting: string, subject: string, ...paragraphs: string[]): Email => ({
  subject,
  text: [greeting, ...paragraphs, "KeepTomorrow"].join("\n\n"),
});

export function extraConfirmEmail(locale: ExtraLocale, platform: Platform, ctx: ExtraEmailContext): Email {
  const s = SPECS[locale];
  return wrap(s.greeting, s.confirmSubject, ...s.confirmBody(s.kind(platform), ctx.confirmUrl));
}

export function extraUnlockRequestedEmail(
  locale: ExtraLocale,
  to: Recipient,
  platform: Platform,
  days: number,
  readyAt: number,
  ctx: ExtraEmailContext,
): Email {
  const s = SPECS[locale];
  return wrap(
    s.greeting,
    s.unlockSubject,
    ...s.unlockBody(s.deviceOf(to, platform), s.kind(platform), days, ctx.date(readyAt)),
    s.stopLine(ctx.stopUrl),
  );
}

export function extraLockRemovedEmail(locale: ExtraLocale, to: Recipient, platform: Platform): Email {
  const s = SPECS[locale];
  return wrap(s.greeting, s.removedSubject, ...s.removedBody(s.deviceOf(to, platform)));
}

export function extraCheckInsStoppedEmail(
  locale: ExtraLocale,
  to: Recipient,
  platform: Platform,
  ctx: ExtraEmailContext,
): Email {
  const s = SPECS[locale];
  return wrap(s.greeting, s.stoppedSubject, ...s.stoppedBody(s.deviceOf(to, platform)), s.stopLine(ctx.stopUrl));
}

export function extraProtectionOffEmail(
  locale: ExtraLocale,
  to: Recipient,
  platform: Platform,
  hours: number,
  ctx: ExtraEmailContext,
): Email {
  const s = SPECS[locale];
  return wrap(s.greeting, s.offSubject, ...s.offBody(s.deviceOf(to, platform), hours), s.stopLine(ctx.stopUrl));
}

export function extraOffAlertsEmail(
  locale: ExtraLocale,
  to: Recipient,
  platform: Platform,
  ctx: ExtraEmailContext,
): Email {
  const s = SPECS[locale];
  return wrap(
    s.greeting,
    s.offAlertsSubject,
    ...s.offAlertsBody(s.deviceOf(to, platform), ctx.confirmUrl),
    s.stopLine(ctx.stopUrl),
  );
}
