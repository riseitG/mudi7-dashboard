package io.github.riseitg.mudi

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

/** Expected values from "openssl passwd -1/-5/-6 -salt …". */
class UnixCryptTest {
    private fun check(expected: String, password: String, salt: String, alg: Int) =
        assertEquals(expected, UnixCrypt.crypt(password, salt, alg))

    @Test fun md5() {
        check("\$1\$saltstri\$YMyguxXMBpd2TEZ.vS/3q1", "Hello world!", "saltstring", 1)
        check("\$1\$abcdefgh\$EONd5v8VmOdzquujNxtAa.", "Grüße 1", "abcdefgh", 1)
    }

    @Test fun sha256() {
        check("\$5\$saltstring\$5B8vYYiY.CVt1RlTTf8KbXBH3hsxY/GNooZaBBGWEc5", "Hello world!", "saltstring", 5)
        check("\$5\$abcdefgh\$W/NKld9xYyxmahA8rwDdr/RGEqq8rP7L820TCrHgBX5", "Grüße 1", "abcdefgh", 5)
    }

    @Test fun sha512() {
        check("\$6\$saltstring\$svn8UoSVapNtMuq1ukKS4tPQd8iKwSMHWjl/O817G3uBnIFNjnQJuesI68u4OTLiBFdcbYEdFCoEOfaS35inz1", "Hello world!", "saltstring", 6)
        check("\$6\$abcdefgh\$3OX4dzso50SfbGlqtnVfSNtB2vKIkkorcfnsqUJxqweJSXHaEtTqMIkT88Qm9Z3sXvfTvGx9BN0gX9/txLB5j0", "Grüße 1", "abcdefgh", 6)
    }

    @Test fun unknownAlgorithm() = assertNull(UnixCrypt.crypt("x", "salt", 2))

    @Test fun hexHash() {
        assertEquals("900150983cd24fb0d6963f7d28e17f72", UnixCrypt.hexHash("abc", "md5"))
        assertEquals("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", UnixCrypt.hexHash("abc", "sha256"))
    }
}
