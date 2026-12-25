package app.keeptomorrow.ui

import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.MutableState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.res.stringResource
import app.keeptomorrow.BuildConfig
import app.keeptomorrow.R
import app.keeptomorrow.lock.Lock
import app.keeptomorrow.lock.LockState
import app.keeptomorrow.lock.Policies
import app.keeptomorrow.lock.RestrictionLevel
import app.keeptomorrow.setup.PairingNotification
import app.keeptomorrow.setup.PhoneSetup

/**
 * Picks the screen from the phone's state: welcome, level choice, optional device-owner setup (Strict only),
 * lock setup, or the protected app. [tick] changes whenever that state may have changed.
 */
@Composable
fun App(tick: Int, approved: MutableState<Boolean>, refresh: () -> Unit) {
    val context = LocalContext.current
    val resources = LocalResources.current
    val welcomed = remember(tick) { Welcome.isDone(context) }
    val owner = remember(tick) { Policies.isOwner(context) }
    val lock = remember(tick) { LockState.load(context) }
    val chosen = remember(tick) {
        Welcome.chosenLevel(context) ?: if (owner && !lock.locked) RestrictionLevel.STRICT else null
    }
    val noNotifications = remember(tick) { !PairingNotification.canShow(context) }
    var unlocking by remember { mutableStateOf(false) }
    var upgrading by remember { mutableStateOf<RestrictionLevel?>(null) }

    // Finish a Standard -> Strict upgrade automatically once device-owner setup completes.
    val finishingStrictUpgrade = lock.locked && lock.level == RestrictionLevel.STANDARD &&
        chosen == RestrictionLevel.STRICT && owner
    LaunchedEffect(finishingStrictUpgrade) {
        if (!finishingStrictUpgrade) return@LaunchedEffect
        val problems = io { Lock.upgradeToStrict(context) }
        Welcome.chooseLevel(context, null)
        context.toast(if (problems.isEmpty()) resources.getString(R.string.toast_upgraded_strict) else problems.joinToString("\n"))
        refresh()
    }

    val needsStrictSetup = BuildConfig.SUPPORTS_STRICT && chosen == RestrictionLevel.STRICT && !owner &&
        (!lock.locked || lock.level != RestrictionLevel.STRICT)

    val cancelStrict = { Welcome.chooseLevel(context, null); refresh() }

    when {
        !welcomed -> WelcomeScreen { Welcome.done(context); refresh() }
        needsStrictSetup && noNotifications -> NotificationsScreen(refresh, onBack = cancelStrict)
        needsStrictSetup -> PhoneSetupScreen(PhoneSetup.step, refresh, onBack = cancelStrict)
        !lock.locked && chosen == null -> ChooseLevelScreen(
            initial = if (BuildConfig.SUPPORTS_STRICT) RestrictionLevel.STRICT else RestrictionLevel.STANDARD,
            onBack = { Welcome.reset(context); refresh() },
        ) { level ->
            Welcome.chooseLevel(context, level)
            refresh()
        }
        !lock.locked -> LockSetupScreen(
            level = chosen!!,
            onBackToLevel = if (owner) null else ({ Welcome.chooseLevel(context, null); refresh() }),
            onLocked = { Welcome.chooseLevel(context, null); refresh() },
        )
        lock.level == RestrictionLevel.LIGHT && chosen == RestrictionLevel.STRICT && owner -> LockSetupScreen(
            level = RestrictionLevel.STRICT,
            upgrading = true,
            onCancel = { Welcome.chooseLevel(context, null); refresh() },
            onLocked = { Welcome.chooseLevel(context, null); refresh() },
        )
        upgrading != null -> {
            val target = upgrading!!
            if (target == RestrictionLevel.STANDARD) {
                LockSetupScreen(
                    level = RestrictionLevel.STANDARD,
                    upgrading = true,
                    onCancel = { upgrading = null },
                    onLocked = { upgrading = null; refresh() },
                )
            } else {
                ChooseLevelScreen(
                    initial = RestrictionLevel.STANDARD,
                    minLevel = RestrictionLevel.STANDARD,
                    upgrading = true,
                    onBack = { upgrading = null },
                ) { picked ->
                    if (picked == RestrictionLevel.STRICT) {
                        upgrading = null
                        Welcome.chooseLevel(context, RestrictionLevel.STRICT)
                        refresh()
                    } else {
                        upgrading = RestrictionLevel.STANDARD
                    }
                }
            }
        }
        unlocking -> UnlockScreen(lock, approved, refresh) { unlocking = false }
        else -> HomeScreen(
            lock = lock,
            onUnlock = { unlocking = true },
            onUpgrade = {
                if (lock.level == RestrictionLevel.LIGHT) {
                    upgrading = RestrictionLevel.LIGHT // Opens the level chooser starting at Standard.
                } else if (lock.level == RestrictionLevel.STANDARD && BuildConfig.SUPPORTS_STRICT) {
                    Welcome.chooseLevel(context, RestrictionLevel.STRICT)
                    refresh()
                }
            },
            onRemoved = refresh,
        )
    }
}

@Composable
fun ChooseLevelScreen(
    initial: RestrictionLevel,
    minLevel: RestrictionLevel = RestrictionLevel.LIGHT,
    upgrading: Boolean = false,
    onBack: () -> Unit,
    onContinue: (RestrictionLevel) -> Unit,
) {
    val maxLevel = if (BuildConfig.SUPPORTS_STRICT) RestrictionLevel.STRICT else RestrictionLevel.STANDARD
    var picked by remember { mutableStateOf(initial.coerceIn(minLevel, maxLevel)) }
    Page(
        stringResource(if (upgrading) R.string.upgrade_level_title else R.string.choose_level_title),
        onBack = onBack,
        buttons = { MainButton(stringResource(R.string.choose_level_continue, levelTitle(picked))) { onContinue(picked) } },
    ) {
        Paragraph(
            stringResource(if (upgrading) R.string.upgrade_level_intro else R.string.choose_level_intro),
        )
        LevelPicker(selected = picked, minLevel = minLevel, maxLevel = maxLevel) { picked = it }
    }
}
