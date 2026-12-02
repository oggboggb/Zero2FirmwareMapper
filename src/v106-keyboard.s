/* Thumb assembly for the byte sequences in ChordPatch.cs.
   Comments list the v1.06 addresses. For v1.08, assemble the GD32 report
   at 0x0800408C with the same helper and table addresses, and relocate the
   Yichip blocks and both branch targets eight bytes forward. */

.syntax unified
.thumb

/* GD32 report builder at 0x080040F4. r0 is the pressed-button mask.
   r3 points two bytes past the modifier byte, at the key array.
   The new table stores usage and modifier mask as a little-endian halfword. */
gd32_report:
    push {r4-r7, lr}
    movs r1, #0
    str r1, [r3]
    str r1, [r3, #4]
    str r1, [r3, #8]
    subs r7, r3, #2
    strb r1, [r7]
    mov r6, r1
    ubfx r0, r0, #0, #12
    ldr r2, gd32_table_pointer
gd32_button:
    lsrs r0, r0, #1
    bcc gd32_next
    ldrh r4, [r2]
    bl 0x0800FBD8
gd32_next:
    adds r2, #2
    cmp r0, #0
    bne gd32_button
    pop {r4-r7, pc}
gd32_table_pointer:
    .word 0x0800FBE8

/* GD32 helper at 0x0800FBD8 in end-of-image fill.
   r6 accumulates the union of modifiers and r7 points to their report byte. */
gd32_helper:
    lsrs r1, r4, #8
    orrs r6, r1
    strb r6, [r7]
    uxtb r4, r4
    cbz r4, gd32_done
    strb r4, [r3], #1
gd32_done:
    bx lr

/* Yichip pressed-button handler at 0x0101E37A.
   r7 selects a 12-byte RAM record. Its key is at offset 6, and r7
   indexes the corresponding modifier mask at 0x0101E3E0.
   r5 points to the report modifier.
   r4 is the next key slot, and [sp, #0x18] is the end of the key array. */
yichip_report:
    movs r0, #12
    muls r0, r7, r0
    ldr r1, [pc, #0x90]
    adds r0, r0, r1
    adr r1, #0x5C
    ldrb r1, [r1, r7]
    ldrb r2, [r5]
    orrs r1, r2
    strb r1, [r5]
    ldrb r6, [r0, #6]
    cmp r6, #0
    beq yichip_done
    ldr r0, [sp, #0x18]
    cmp r4, r0
    bhs yichip_done
    strb r6, [r4]
    adds r4, #1
yichip_done:
    b 0x0101E3F4

/* Yichip loop continuation at 0x0101E3FC.
   Keep collecting modifiers after all six key slots are filled. */
yichip_continue:
    b 0x0101E366
    nop
    nop
