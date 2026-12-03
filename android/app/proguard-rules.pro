# Kadb (phone setup without a PC) uses Bouncy Castle through its JCA provider, which loads
# algorithm classes by name.
-keep class org.bouncycastle.jcajce.provider.** { *; }
-keep class org.bouncycastle.jce.provider.** { *; }
-dontwarn org.bouncycastle.**

# Enum names are saved in settings and used in file names, so they must not change.
-keepclassmembers enum app.keeptomorrow.** { <fields>; }

# Native DNS entry points use this class and its method names.
-keep class app.keeptomorrow.filter.TcpDnsEndpoint { *; }
