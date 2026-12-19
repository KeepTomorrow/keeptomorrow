package app.keeptomorrow.filter

/**
 * Verified retail banking, TAN/2FA, payment and national eID apps kept outside our local VPN
 * ([android.net.VpnService.Builder.addDisallowedApplication]). Many banking apps refuse login when
 * their active network carries TRANSPORT_VPN. None of these apps is a general-purpose browser.
 * Every package listed here must also appear in `<queries>` in AndroidManifest.xml so Android 11+
 * package visibility allows excluding it.
 */
object BankingApps {
    val PACKAGES = listOf(
        // Germany (banks, TAN & eID)
        "com.starfinanz.smob.android.sfinanzstatus", // Sparkasse
        "com.starfinanz.mobile.android.pushtan", // S-pushTAN
        "com.dkbcodefactory.banking", // DKB
        "de.ingdiba.bankingapp", // ING Deutschland
        "de.commerzbanking.mobil", // Commerzbank
        "com.commerzbank.photoTAN", // Commerzbank photoTAN
        "com.db.pwcc.dbmobile", // Deutsche Bank
        "com.db.pbc.phototan.db", // Deutsche Bank photoTAN
        "de.postbank.banking", // Postbank
        "de.postbank.bestsign", // Postbank BestSign
        "de.fiduciagad.banking.vr", // VR Banking
        "de.fiduciagad.securego.vr", // VR SecureGo plus
        "de.c24.bankapp", // C24 Bank
        "de.comdirect.app", // comdirect
        "com.comdirect.phototan", // comdirect photoTAN
        "de.number26.android", // N26
        "de.consorsbank", // Consorsbank
        "com.governikus.ausweisapp2", // AusweisApp

        // Nordics (Denmark, Sweden, Norway, Finland)
        "dk.mitid.app.android", // MitID
        "dk.danskebank.mobilepay", // MobilePay (DK)
        "fi.danskebank.mobilepay", // MobilePay (FI)
        "com.danskebank.mobilebank3.dk", // Danske Bank DK
        "com.nordea.mobiletoken", // Nordea ID
        "com.lunarway.app", // Lunar
        "com.bankid.bus", // BankID (SE)
        "se.bankgirot.swish", // Swish
        "no.dnb.vipps", // Vipps
        "no.vipps.bankid", // BankID (NO)

        // Netherlands, Switzerland & France
        "com.ing.mobile", // ING Netherlands
        "nl.rabomobiel", // Rabobank
        "com.abnamro.nl.mobile.payments", // ABN AMRO
        "nl.rijksoverheid.digid.pub", // DigiD
        "com.ubs.swidKXJ.android", // UBS
        "ch.postfinance.android", // PostFinance
        "net.bnpparibas.mescomptes", // BNP Paribas
        "mobi.societegenerale.mobile.lappli", // Societe Generale
        "fr.creditagricole.androidapp", // Credit Agricole

        // United Kingdom
        "co.uk.getmondo", // Monzo
        "com.starlingbank.android", // Starling Bank
        "com.barclays.android.barclaysmobilebanking", // Barclays
        "com.grppl.android.shell.CMBlloydsTSB73", // Lloyds Bank
        "com.grppl.android.shell.halifax", // Halifax
        "com.grppl.android.shell.BOS", // Bank of Scotland
        "uk.co.hsbc.hsbcukmobilebanking", // HSBC UK
        "com.rbs.mobile.android.natwest", // NatWest
        "com.rbs.mobile.android.rbs", // Royal Bank of Scotland
        "uk.co.santander.santanderUK", // Santander UK
        "co.uk.Nationwide.Mobile", // Nationwide
        "com.chase.intl", // Chase UK

        // United States
        "com.chase.sig.android", // Chase
        "com.infonow.bofa", // Bank of America
        "com.wf.wellsfargomobile", // Wells Fargo
        "com.citi.citimobile", // Citibank
        "com.konylabs.capitalone", // Capital One
        "com.usbank.mobilebanking", // U.S. Bank
        "com.pnc.ecommerce.mobile", // PNC
        "com.tdbank", // TD Bank (US)
        "com.ally.MobileBanking", // Ally
        "com.sofi.mobile", // SoFi
        "com.discoverfinancial.mobile", // Discover
        "com.americanexpress.android.acctsvcs.us", // American Express

        // Canada & Australia
        "com.td", // TD Canada
        "com.rbc.mobile.android", // RBC
        "com.scotiabank.banking", // Scotiabank
        "com.bmo.mobile", // BMO
        "com.cibc.android.mobi", // CIBC
        "com.commbank.netbank", // CommBank
        "com.anz.android.gomoney", // ANZ
        "org.westpac.bank", // Westpac
        "au.com.nab.mobile", // NAB

        // Neobanks, everyday payments & 2FA authenticators
        "com.revolut.revolut", // Revolut
        "com.transferwise.android", // Wise
        "com.bunq.android", // bunq
        "com.myklarnamobile", // Klarna
        "com.paypal.android.p2pmobile", // PayPal
        "com.venmo", // Venmo
        "com.squareup.cash", // Cash App
        "com.google.android.apps.walletnfcrel", // Google Wallet
        "com.samsung.android.spay", // Samsung Wallet
        "com.google.android.apps.authenticator2", // Google Authenticator
        "com.azure.authenticator", // Microsoft Authenticator
    )
}
