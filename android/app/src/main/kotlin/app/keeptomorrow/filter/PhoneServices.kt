package app.keeptomorrow.filter

/**
 * The phone's own calling and texting services. They stay outside our tunnel, as if there were no
 * VPN: Wi-Fi calling (and texts over Wi-Fi) can fail when its lookups go through one, as seen on
 * Samsung. Android excludes apps by account, so everything sharing these accounts stays out too.
 * That's safe: none of them browses, and Android refuses web views in the system and phone accounts.
 */
object PhoneServices {
    val PACKAGES = listOf(
        "com.android.phone", // Calls, texts and carrier settings: Android's phone account
        "com.google.android.iwlan", // Wi-Fi calling on Pixel and other recent phones
        "com.google.android.ims", // Google Carrier Services (RCS and carrier calling)
        "com.sec.epdg", // Wi-Fi calling on Samsung
        "com.sec.imsservice", // Calls and texts over 4G and Wi-Fi on Samsung: its system account
    )
}
