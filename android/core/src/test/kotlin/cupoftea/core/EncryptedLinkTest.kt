package cupoftea.core

import cupoftea.core.profiles.EncryptedSubscriptionLink
import cupoftea.core.profiles.SubscriptionException
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertThrows
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import java.security.MessageDigest
import java.security.SecureRandom
import java.util.Base64
import javax.crypto.Cipher
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec

class EncryptedLinkTest {
    companion object {
        private const val EXPECTED_FP = "b6bf708471cc90043232967660aade86a50b4e57929db2e53c5fa34db624c08c"
        const val PINNED_PAYLOAD =
            "AAECAwQFBgcICQoLNyIQL3rDwRZqnyoD8pGKSLXP6o8NdSXQVSSALNbbUyIr__tWGFUexdIfKvvmDnuDGbmBvuppfNef6aKNZUwOm4c-Sg"

        fun encrypt(url: String, name: String? = null, scheme: String = "cupoftea"): String {
            val map = linkedMapOf<String, Any>("url" to url, "v" to 1)
            if (name != null) map["n"] = name
            val plaintext = Js.stringify(map).toByteArray(Charsets.UTF_8)
            val iv = ByteArray(12).also { SecureRandom().nextBytes(it) }
            val cipher = Cipher.getInstance("AES/GCM/NoPadding")
            cipher.init(Cipher.ENCRYPT_MODE, SecretKeySpec(EncryptedSubscriptionLink.KEY_V1, "AES"), GCMParameterSpec(128, iv))
            val ctAndTag = cipher.doFinal(plaintext)
            val wire = iv + ctAndTag
            val b64url = Base64.getUrlEncoder().withoutPadding().encodeToString(wire)
            return "$scheme://crypt1/$b64url"
        }
    }

    @Test
    fun keyFingerprintMatchesReference() {
        val digest = MessageDigest.getInstance("SHA-256").digest(EncryptedSubscriptionLink.KEY_V1)
        val hex = digest.joinToString("") { "%02x".format(it) }
        assertEquals(EXPECTED_FP, hex)
    }

    @Test
    fun decryptsPinnedCrossPlatformVector() {
        val link = "app://crypt1/$PINNED_PAYLOAD"
        assertTrue(EncryptedSubscriptionLink.isEncrypted(link))
        val dec = EncryptedSubscriptionLink.decrypt(link)
        assertEquals("https://sub.example.com/test-vector", dec.url)
        assertNull(dec.name)
    }

    @Test
    fun decryptsWithNameAndTrailingSlash() {
        val url = "https://panel.example/sub?t=1&f=2"
        val link = encrypt(url, name = "  Test VPN  ", scheme = "APP") + "/"
        val dec = EncryptedSubscriptionLink.decrypt(link)
        assertEquals(url, dec.url)
        assertEquals("Test VPN", dec.name)
    }

    @Test
    fun rejectsTamperedAndInvalidPayloads() {
        val valid = encrypt("https://panel.example/sub")
        val i = valid.length - 5
        val flipped = if (valid[i] == 'A') 'B' else 'A'
        val tampered = valid.substring(0, i) + flipped + valid.substring(i + 1)
        assertThrows(SubscriptionException::class.java) { EncryptedSubscriptionLink.decrypt(tampered) }
        assertThrows(SubscriptionException::class.java) { EncryptedSubscriptionLink.decrypt("app://crypt1/AAAA") }
        assertThrows(SubscriptionException::class.java) { EncryptedSubscriptionLink.decrypt(encrypt("ftp://panel.example/sub")) }
        assertFalse(EncryptedSubscriptionLink.isEncrypted("app://add/https://panel.example/sub"))
    }
}
