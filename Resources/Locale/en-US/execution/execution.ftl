execution-verb-name = Execute
execution-verb-message = Use your weapon to execute someone.

suicide-verb-name = Suicide
suicide-verb-message = Use your weapon to suicide.

gun-suicide-verb-name = Shoot yourself
gun-suicide-verb-message = Shoot yourself with your gun.

# All the below localisation strings have access to the following variables
# attacker (the person committing the execution)
# victim (the person being executed)
# weapon (the weapon used for the execution)

execution-popup-melee-initial-internal = You ready {THE($weapon)} against {$victim}'s throat.
execution-popup-melee-initial-external = {$attacker} readies {POSS-ADJ($attacker)} {$weapon} against the throat of {$victim}.
execution-popup-melee-complete-internal = You slit the throat of {$victim}!
execution-popup-melee-complete-external = {$attacker} slits the throat of {$victim}!

execution-popup-self-initial-internal = You ready {THE($weapon)} against your own throat.
execution-popup-self-initial-external = {$attacker} readies {POSS-ADJ($attacker)} {$weapon} against their own throat.
execution-popup-self-complete-internal = You slit your own throat!
execution-popup-self-complete-external = {$attacker} slits their own throat!

execution-popup-gun-initial-internal = You point the muzzle of {THE($weapon)} at {$victim}'s {$part}.
execution-popup-gun-initial-external = {$attacker} points the muzzle of {POSS-ADJ($attacker)} {$weapon} at {$victim}'s {$part}.
execution-popup-gun-complete-internal = You shoot {$victim} in the {$part}!
execution-popup-gun-complete-external = {$attacker} shoots {$victim} in the {$part}!
execution-popup-gun-empty = {CAPITALIZE(THE($weapon))} clicks.

execution-popup-self-gun-initial-internal = You point the muzzle of {THE($weapon)} at your {$part}.
execution-popup-self-gun-initial-external = {$attacker} points the muzzle of {POSS-ADJ($attacker)} {$weapon} at {POSS-ADJ($attacker)} {$part}.
execution-popup-self-gun-complete-internal = You shoot yourself in the {$part}!
execution-popup-self-gun-complete-external = {$attacker} shoots {REFLEXIVE($attacker)} in the {$part}!
