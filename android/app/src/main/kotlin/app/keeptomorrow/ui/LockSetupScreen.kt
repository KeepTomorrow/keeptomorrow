package app.keeptomorrow.ui

import android.app.Activity
import android.content.Context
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
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.input.KeyboardType
import app.keeptomorrow.R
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
    stringResource(R.string.setup_mode_title),
    onBack = onBack,
    buttons = { MainButton(stringResource(R.string.action_continue), enabled = mode != null, onClick = onNext) },
) {
    Choice(
        stringResource(R.string.setup_mode_trusted_title),
        stringResource(R.string.setup_mode_trusted_desc, Unlock.waitingDays(UnlockMode.TRUSTED_PERSON)),
        selected = mode == UnlockMode.TRUSTED_PERSON,
    ) { onChoose(UnlockMode.TRUSTED_PERSON) }
    Choice(
        stringResource(R.string.setup_mode_waiting_title),
        stringResource(R.string.setup_mode_waiting_desc, Unlock.waitingDays(UnlockMode.WAITING_PERIOD)),
        selected = mode == UnlockMode.WAITING_PERIOD,
    ) { onChoose(UnlockMode.WAITING_PERIOD) }
}

@Composable
private fun ChoosePin(onBack: () -> Unit, onDone: (String) -> Unit) {
    var pin by remember { mutableStateOf("") }
    var again by remember { mutableStateOf("") }
    val error = when {
        pin.isNotEmpty() && !Pin.isValid(pin) -> stringResource(R.string.setup_pin_too_short, Pin.MIN_LENGTH)
        again.length >= pin.length && again.isNotEmpty() && again != pin -> stringResource(R.string.setup_pin_mismatch)
        else -> null
    }
    Page(
        stringResource(R.string.setup_pin_title),
        onBack = onBack,
        buttons = { MainButton(stringResource(R.string.setup_pin_save), enabled = Pin.isValid(pin) && again == pin) { onDone(pin) } },
    ) {
        Paragraph(stringResource(R.string.setup_pin_desc, Pin.MIN_LENGTH))
        PinField(pin, stringResource(R.string.label_pin)) { pin = it }
        PinField(again, stringResource(R.string.label_pin_again)) { again = it }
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
        stringResource(R.string.setup_email_title),
        onBack = onBack,
        buttons = {
            MainButton(stringResource(R.string.action_continue), enabled = contact != null && agreed) { onDone(contact) }
            OtherButton(stringResource(R.string.setup_email_skip)) { onDone(null) }
        },
    ) {
        Paragraph(stringResource(R.string.setup_email_intro))
        OutlinedTextField(
            email,
            onValueChange = { email = it },
            modifier = Modifier.fillMaxWidth(),
            label = { Text(stringResource(R.string.setup_email_label)) },
            supportingText = if (badEmail) ({ Text(stringResource(R.string.setup_email_invalid)) }) else null,
            isError = badEmail,
            singleLine = true,
            keyboardOptions = KeyboardOptions(autoCorrectEnabled = false, keyboardType = KeyboardType.Email),
        )
        OutlinedTextField(
            name,
            onValueChange = { name = it },
            modifier = Modifier.fillMaxWidth(),
            label = { Text(stringResource(R.string.setup_name_label)) },
            supportingText = {
                Text(
                    stringResource(
                        if (Contact.isName(name)) R.string.setup_name_hint else R.string.setup_name_invalid,
                    ),
                )
            },
            isError = !Contact.isName(name),
            singleLine = true,
        )
        Agree(stringResource(R.string.setup_email_consent), agreed) { agreed = it }
        Paragraph(stringResource(R.string.setup_email_withdraw))
    }
}

@Composable
private fun ChooseCategories(level: RestrictionLevel, mode: UnlockMode?, onBack: () -> Unit, onNext: () -> Unit) {
    val context = LocalContext.current
    var enabled by remember { mutableStateOf(Category.enabled(context)) }
    Page(
        stringResource(R.string.setup_categories_title),
        onBack = onBack,
        buttons = { MainButton(stringResource(R.string.action_continue), onClick = onNext) },
    ) {
        Paragraph(stringResource(R.string.setup_categories_intro))
        for (category in Category.available(context)) {
            Toggle(category.title(context), category.description(context), on = category in enabled) { on ->
                Category.set(context, category, on, approved = true) // Not locked yet, so off is fine too.
                enabled = Category.enabled(context)
            }
        }
        Paragraph(
            if (level.requiresUnlock && mode != null) stringResource(R.string.setup_categories_locked_note, approvalBy(mode))
            else stringResource(R.string.setup_categories_light_note),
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
    val resources = LocalResources.current
    val scope = rememberCoroutineScope()
    var locking by remember { mutableStateOf(false) }
    val extras = Category.enabled(context).joinToString { it.title(context) }

    fun finishLock() {
        locking = true
        scope.launch {
            val problems = io {
                Lock.lock(context, mode, pin, level).also {
                    if (level.requiresUnlock) Alerts.choose(context, contact)
                }
            }
            val doneText = resources.getString(
                if (level.requiresUnlock) R.string.setup_confirm_done_locked else R.string.setup_confirm_done_light,
            )
            context.toast(if (problems.isEmpty()) doneText else problems.joinToString("\n"))
            onLocked()
        }
    }

    val vpnPermission = rememberLauncherForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
        if (result.resultCode == Activity.RESULT_OK) finishLock()
        else context.toast(resources.getString(R.string.setup_confirm_vpn_needed))
    }

    val actionLabel = when {
        !level.requiresUnlock -> stringResource(R.string.setup_confirm_action_light)
        upgrading -> stringResource(R.string.setup_confirm_action_upgrade, levelTitle(level))
        else -> stringResource(R.string.setup_confirm_action_lock)
    }

    Page(
        stringResource(if (level.requiresUnlock) R.string.setup_confirm_title_lock else R.string.setup_confirm_title_light),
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
                stringResource(R.string.setup_confirm_bullet_level, levelTitle(level)),
                stringResource(R.string.setup_confirm_bullet_gambling),
                if (extras.isNotEmpty()) stringResource(R.string.setup_confirm_bullet_extras, extras) else null,
                stringResource(
                    when (level) {
                        RestrictionLevel.LIGHT -> R.string.setup_confirm_bullet_light
                        RestrictionLevel.STANDARD -> R.string.setup_confirm_bullet_standard
                        RestrictionLevel.STRICT -> R.string.setup_confirm_bullet_strict
                    },
                ),
                if (level.requiresUnlock) stringResource(R.string.setup_confirm_bullet_unlock, approvalBy(mode)) else null,
                when {
                    !level.requiresUnlock || mode != UnlockMode.TRUSTED_PERSON -> null
                    contact != null -> stringResource(R.string.setup_confirm_bullet_emails_on, contact.email)
                    else -> stringResource(R.string.setup_confirm_bullet_emails_off)
                },
            ),
        )
        if (locking) CircularProgressIndicator()
    }
}

/** Who or what has to agree before the lock loosens. */
@Composable
fun approvalBy(mode: UnlockMode): String = approvalBy(LocalContext.current, mode)

fun approvalBy(context: Context, mode: UnlockMode): String = when (mode) {
    UnlockMode.TRUSTED_PERSON -> context.getString(R.string.approval_trusted, Unlock.waitingDays(mode))
    UnlockMode.WAITING_PERIOD -> context.getString(R.string.approval_waiting, Unlock.waitingDays(mode))
}
