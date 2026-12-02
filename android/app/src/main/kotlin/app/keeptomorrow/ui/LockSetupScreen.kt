package app.keeptomorrow.ui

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
import app.keeptomorrow.lock.Unlock
import app.keeptomorrow.lock.UnlockMode
import kotlinx.coroutines.launch

internal enum class LockStep { MODE, PIN, EMAIL, CATEGORIES, CONFIRM }

/**
 * Choose how to unlock, the trusted person's PIN and whether they get emails, extra categories, then
 * lock. With [onCancel], it changes how a locked phone unlocks instead.
 */
@Composable
fun LockSetupScreen(onCancel: (() -> Unit)? = null, onLocked: () -> Unit) {
    val context = LocalContext.current
    var step by remember { mutableStateOf(LockStep.MODE) }
    var mode by remember { mutableStateOf<UnlockMode?>(null) }
    var pin by remember { mutableStateOf<String?>(null) }
    var contact by remember { mutableStateOf(Alerts.contact(context)) }
    fun move(by: Int) {
        val steps = lockSteps(mode, changing = onCancel != null, Category.available(context))
        step = steps[steps.indexOf(step) + by]
    }

    when (step) {
        LockStep.MODE -> ChooseMode(mode, onCancel, onChoose = { mode = it }) { move(1) }
        LockStep.PIN -> ChoosePin(onBack = { move(-1) }) {
            pin = it
            move(1)
        }
        LockStep.EMAIL -> ChooseEmail(contact, onBack = { move(-1) }) {
            contact = it
            move(1)
        }
        LockStep.CATEGORIES -> ChooseCategories(mode!!, onBack = { move(-1) }) { move(1) }
        LockStep.CONFIRM -> {
            val emails = contact.takeIf { mode == UnlockMode.TRUSTED_PERSON } // A waiting period emails no one.
            ConfirmLock(mode!!, pin, emails, onBack = { move(-1) }, onLocked)
        }
    }
}

/**
 * The steps in order. Changing a lock leaves the categories alone: Home switches them on, and
 * switching them off is an unlock action of its own. A build without category lists skips them.
 */
internal fun lockSteps(mode: UnlockMode?, changing: Boolean, categories: List<Category>) = listOfNotNull(
    LockStep.MODE,
    LockStep.PIN.takeIf { mode == UnlockMode.TRUSTED_PERSON },
    LockStep.EMAIL.takeIf { mode == UnlockMode.TRUSTED_PERSON },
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
                "is removed, or when this phone stops checking in. Never about what you browse.",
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
                "lock state and a daily check-in to KeepTomorrow's server, which emails them when an unlock is " +
                "requested, the lock is removed or check-ins stop. This shows KeepTomorrow that I use a " +
                "self-exclusion tool.",
            agreed,
        ) { agreed = it }
        Paragraph("To withdraw it later, change who can unlock it or remove the lock. More at keeptomorrow.app/privacy.")
    }
}

@Composable
private fun ChooseCategories(mode: UnlockMode, onBack: () -> Unit, onNext: () -> Unit) {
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
        Paragraph("Once locked, switching one off needs ${approvalBy(mode)}.")
    }
}

@Composable
private fun ConfirmLock(mode: UnlockMode, pin: String?, contact: Contact?, onBack: () -> Unit, onLocked: () -> Unit) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    var locking by remember { mutableStateOf(false) }
    val extras = Category.enabled(context).joinToString { it.title }
    Page(
        "Ready to lock",
        onBack = onBack.takeUnless { locking },
        buttons = {
            MainButton("Lock now", enabled = !locking) {
                locking = true
                scope.launch {
                    val problems = io { Lock.lock(context, mode, pin).also { Alerts.choose(context, contact) } }
                    context.toast(if (problems.isEmpty()) "Locked." else problems.joinToString("\n"))
                    onLocked()
                }
            }
        },
    ) {
        Bullets(
            listOfNotNull(
                "Gambling sites are blocked on this phone.",
                if (extras.isNotEmpty()) "Also blocked: $extras." else null,
                "KeepTomorrow can't be uninstalled or stopped.",
                "Safe mode, factory reset, other VPNs and Private DNS are blocked.",
                "To unlock you need ${approvalBy(mode)}.",
                when {
                    mode != UnlockMode.TRUSTED_PERSON -> null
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
