package app.keeptomorrow.ui

import android.app.Activity
import android.net.VpnService
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.input.KeyboardType
import app.keeptomorrow.alerts.Alerts
import app.keeptomorrow.alerts.Contact
import app.keeptomorrow.filter.Category
import app.keeptomorrow.lock.Lock
import app.keeptomorrow.lock.Pin
import app.keeptomorrow.lock.RestrictionLevel
import app.keeptomorrow.lock.Unlock
import app.keeptomorrow.lock.UnlockMode
import kotlinx.coroutines.launch

internal enum class LockStep { MODE, PIN, EMAIL, CATEGORIES, CONFIRM }

/**
 * Choose how to unlock (for Standard/Strict), the trusted person's PIN and whether they get emails,
 * extra categories, then activate protection. With [onCancel], changes how a locked phone unlocks
 * or upgrades an existing Light installation.
 */
@Composable
fun LockSetupScreen(
    level: RestrictionLevel = RestrictionLevel.STRICT,
    upgrading: Boolean = false,
    onCancel: (() -> Unit)? = null,
    onBackToLevel: (() -> Unit)? = null,
    onLocked: () -> Unit,
) {
    val context = LocalContext.current
    val changing = onCancel != null && !upgrading
    val available = remember { Category.available(context) }
    val initialSteps = remember(level, changing, upgrading, available) {
        lockSteps(mode = null, changing = changing || upgrading, categories = available, level = level)
    }
    var step by remember(level) { mutableStateOf(initialSteps.first()) }
    var mode by remember { mutableStateOf<UnlockMode?>(null) }
    var pin by remember { mutableStateOf<String?>(null) }
    var contact by remember { mutableStateOf(Alerts.contact(context)) }
    fun move(by: Int) {
        val steps = lockSteps(mode, changing = changing || upgrading, available, level)
        val nextIndex = steps.indexOf(step) + by
        if (nextIndex < 0) (onCancel ?: onBackToLevel)?.invoke()
        else step = steps[nextIndex]
    }

    when (step) {
        LockStep.MODE -> ChooseMode(mode, onCancel ?: onBackToLevel, onChoose = { mode = it }) { move(1) }
        LockStep.PIN -> ChoosePin(onBack = { move(-1) }) {
            pin = it
            move(1)
        }
        LockStep.EMAIL -> ChooseEmail(contact, onBack = { move(-1) }) {
            contact = it
            move(1)
        }
        LockStep.CATEGORIES -> ChooseCategories(level, mode, onBack = { move(-1) }) { move(1) }
        LockStep.CONFIRM -> {
            val effectiveMode = if (level.requiresUnlock) mode!! else UnlockMode.WAITING_PERIOD
            val emails = contact.takeIf { level.requiresUnlock && effectiveMode == UnlockMode.TRUSTED_PERSON }
            ConfirmLock(level, effectiveMode, pin, emails, upgrading, onBack = { move(-1) }, onLocked)
        }
    }
}

/**
 * The steps in order. Light skips unlock mode/PIN/email. Changing or upgrading a lock leaves
 * categories alone. A build without category lists skips them.
 */
internal fun lockSteps(
    mode: UnlockMode?,
    changing: Boolean,
    categories: List<Category>,
    level: RestrictionLevel = RestrictionLevel.STRICT,
) = listOfNotNull(
    LockStep.MODE.takeIf { level.requiresUnlock },
    LockStep.PIN.takeIf { level.requiresUnlock && mode == UnlockMode.TRUSTED_PERSON },
    LockStep.EMAIL.takeIf { level.requiresUnlock && mode == UnlockMode.TRUSTED_PERSON },
    LockStep.CATEGORIES.takeIf { !changing && categories.isNotEmpty() },
    LockStep.CONFIRM,
)

@Composable
private fun ChooseMode(mode: UnlockMode?, onBack: (() -> Unit)?, onChoose: (UnlockMode) -> Unit, onNext: () -> Unit) = Page(
    "Who can unlock it?",
    onBack = onBack,
    buttons = { MainButton("Continue", enabled = mode != null, onClick = onNext) },
) {
    Choice(
        "A trusted person",
        "Someone you trust chooses a PIN, and only they can unlock it. If you can't reach them, " +
            "you can still ask for an unlock, which opens after ${Unlock.waitingDays(UnlockMode.TRUSTED_PERSON)} days.",
        selected = mode == UnlockMode.TRUSTED_PERSON,
    ) { onChoose(UnlockMode.TRUSTED_PERSON) }
    Choice(
        "A waiting period",
        "No one else is involved. You can ask for an unlock at any time, " +
            "and it opens after ${Unlock.waitingDays(UnlockMode.WAITING_PERIOD)} days.",
        selected = mode == UnlockMode.WAITING_PERIOD,
    ) { onChoose(UnlockMode.WAITING_PERIOD) }
}

@Composable
private fun ChoosePin(onBack: () -> Unit, onDone: (String) -> Unit) {
    var pin by remember { mutableStateOf("") }
    var again by remember { mutableStateOf("") }
    val error = when {
        pin.isNotEmpty() && !Pin.isValid(pin) -> "At least ${Pin.MIN_LENGTH} digits."
        again.length >= pin.length && again.isNotEmpty() && again != pin -> "The PINs don't match."
        else -> null
    }
    Page(
        "Hand the phone to your trusted person",
        onBack = onBack,
        buttons = { MainButton("Save PIN", enabled = Pin.isValid(pin) && again == pin) { onDone(pin) } },
    ) {
        Paragraph("Please choose a PIN of at least ${Pin.MIN_LENGTH} digits and type it twice. Keep it to yourself.")
        PinField(pin, "PIN") { pin = it }
        PinField(again, "PIN again") { again = it }
        if (error != null) Text(error, color = MaterialTheme.colorScheme.error)
    }
}

/** Optional: emails to the trusted person, through our server. Only with the user's explicit consent. */
@Composable
private fun ChooseEmail(chosen: Contact?, onBack: () -> Unit, onDone: (Contact?) -> Unit) {
    var email by remember { mutableStateOf(chosen?.email.orEmpty()) }
    var name by remember { mutableStateOf(chosen?.name.orEmpty()) }
    var agreed by remember { mutableStateOf(false) } // Never ticked in advance.
    val contact = Contact.of(email, name)
    val badEmail = email.isNotBlank() && Contact.email(email) == null
    Page(
        "Email your trusted person?",
        onBack = onBack,
        buttons = {
            MainButton("Continue", enabled = contact != null && agreed) { onDone(contact) }
            OtherButton("Don't email anyone") { onDone(null) }
        },
    ) {
        Paragraph(
            "If you like, KeepTomorrow emails them when you ask for an unlock without their PIN, when the lock " +
                "is removed, when this phone stops checking in, or when protection was off for more than about " +
                "6 hours. Never about what you browse.",
        )
        OutlinedTextField(
            email,
            onValueChange = { email = it },
            modifier = Modifier.fillMaxWidth(),
            label = { Text("Their email address") },
            supportingText = if (badEmail) ({ Text("That isn't an email address.") }) else null,
            isError = badEmail,
            singleLine = true,
            keyboardOptions = KeyboardOptions(autoCorrectEnabled = false, keyboardType = KeyboardType.Email),
        )
        OutlinedTextField(
            name,
            onValueChange = { name = it },
            modifier = Modifier.fillMaxWidth(),
            label = { Text("Your first name (optional)") },
            supportingText = {
                Text(
                    if (Contact.isName(name)) "Shown in emails so they know who it's about."
                    else "Only letters, spaces, hyphens and apostrophes, up to 40.",
                )
            },
            isError = !Contact.isName(name),
            singleLine = true,
        )
        Agree(
            "I agree that this phone sends my trusted person's email address, my first name if I gave one, its " +
                "lock state and a daily check-in with how long protection was off to KeepTomorrow's server, which " +
                "emails them when an unlock is requested, the lock is removed, check-ins stop or protection was " +
                "off for hours. This shows KeepTomorrow that I use a self-exclusion tool.",
            agreed,
        ) { agreed = it }
        Paragraph("To withdraw it later, change who can unlock it or remove the lock. More at keeptomorrow.app/privacy.")
    }
}

@Composable
private fun ChooseCategories(level: RestrictionLevel, mode: UnlockMode?, onBack: () -> Unit, onNext: () -> Unit) {
    val context = LocalContext.current
    var enabled by remember { mutableStateOf(Category.enabled(context)) }
    Page("Block more?", onBack = onBack, buttons = { MainButton("Continue", onClick = onNext) }) {
        Paragraph("Gambling is always blocked. These are optional. You can switch them on later at any time.")
        for (category in Category.available(context)) {
            Toggle(category.title, category.description, on = category in enabled) { on ->
                Category.set(context, category, on, approved = true) // Not locked yet, so off is fine too.
                enabled = Category.enabled(context)
            }
        }
        Paragraph(
            if (level.requiresUnlock && mode != null) "Once locked, switching one off needs ${approvalBy(mode)}."
            else "At Light level, you can switch these on or off anytime.",
        )
    }
}

@Composable
private fun ConfirmLock(
    level: RestrictionLevel,
    mode: UnlockMode,
    pin: String?,
    contact: Contact?,
    upgrading: Boolean,
    onBack: () -> Unit,
    onLocked: () -> Unit,
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    var locking by remember { mutableStateOf(false) }
    val extras = Category.enabled(context).joinToString { it.title }

    fun finishLock() {
        locking = true
        scope.launch {
            val problems = io {
                Lock.lock(context, mode, pin, level).also {
                    if (level.requiresUnlock) Alerts.choose(context, contact)
                }
            }
            val doneText = if (level.requiresUnlock) "Locked." else "Light protection is on."
            context.toast(if (problems.isEmpty()) doneText else problems.joinToString("\n"))
            onLocked()
        }
    }

    val vpnPermission = rememberLauncherForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
        if (result.resultCode == Activity.RESULT_OK) finishLock()
        else context.toast("Allow VPN permission so KeepTomorrow can block gambling sites.")
    }

    val actionLabel = when {
        !level.requiresUnlock -> "Turn on Light protection"
        upgrading -> "Upgrade to ${levelTitle(level)}"
        else -> "Lock now"
    }

    Page(
        if (level.requiresUnlock) "Ready to lock" else "Ready to protect",
        onBack = onBack.takeUnless { locking },
        buttons = {
            MainButton(actionLabel, enabled = !locking) {
                val consent = if (level.requiresDeviceOwner) null else VpnService.prepare(context)
                if (consent != null) vpnPermission.launch(consent)
                else finishLock()
            }
        },
    ) {
        Bullets(
            listOfNotNull(
                "Restriction level: ${levelTitle(level)} (Free).",
                "Gambling sites are blocked on this phone.",
                if (extras.isNotEmpty()) "Also blocked: $extras." else null,
                when (level) {
                    RestrictionLevel.LIGHT -> "No device-owner setup. You can switch protection off or uninstall anytime."
                    RestrictionLevel.STANDARD -> "No device-owner setup. In-app changes require your unlock, and you can upgrade to Strict anytime."
                    RestrictionLevel.STRICT -> "KeepTomorrow can't be uninstalled or stopped. Safe mode, factory reset, other VPNs and Private DNS are blocked."
                },
                if (level.requiresUnlock) "To unlock, downgrade or remove the lock you need ${approvalBy(mode)}." else null,
                when {
                    !level.requiresUnlock || mode != UnlockMode.TRUSTED_PERSON -> null
                    contact != null -> "${contact.email} gets lock emails once they confirm."
                    else -> "No one gets lock emails."
                },
            ),
        )
        if (locking) CircularProgressIndicator()
    }
}

/** Who or what has to agree before the lock loosens. */
fun approvalBy(mode: UnlockMode) = when (mode) {
    UnlockMode.TRUSTED_PERSON ->
        "your trusted person's PIN, or a ${Unlock.waitingDays(mode)}-day wait if you can't reach them"
    UnlockMode.WAITING_PERIOD -> "a ${Unlock.waitingDays(mode)}-day wait after you ask"
}
