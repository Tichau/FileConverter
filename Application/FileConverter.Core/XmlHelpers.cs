// <copyright file="XmlHelpers.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter
{
    using System;
    using System.Collections.Concurrent;
    using System.IO;
    using System.Text;
    using System.Xml;
    using System.Xml.Serialization;

    public static class XmlHelpers
    {
        private static readonly XmlReaderSettings ReaderSettings = new XmlReaderSettings { IgnoreWhitespace = true, IgnoreComments = true };

        // .NET doesn't cache the serializers created with a root attribute, and they are slow to create.
        private static readonly ConcurrentDictionary<(Type Type, string Root), XmlSerializer> Serializers = new ConcurrentDictionary<(Type Type, string Root), XmlSerializer>();

        public static void LoadFromFile<T>(string root, string path, out T deserializedObject)
        {
            using (FileStream stream = File.OpenRead(path))
            {
                deserializedObject = Load<T>(root, stream);
            }
        }

        public static void LoadFromResource<T>(string root, string resourceName, out T deserializedObject)
        {
            using (Stream stream = typeof(XmlHelpers).Assembly.GetManifestResourceStream(resourceName))
            {
                deserializedObject = Load<T>(root, stream);
            }
        }

        public static void SaveToFile<T>(string root, string path, T objectToSerialize)
        {
            ArgumentNullException.ThrowIfNull(objectToSerialize);
            XmlWriterSettings settings = new XmlWriterSettings { Indent = true, IndentChars = "    ", Encoding = new UTF8Encoding(false) };
            using (XmlWriter writer = XmlWriter.Create(path, settings))
            {
                GetSerializer(typeof(T), root).Serialize(writer, objectToSerialize);
            }
        }

        private static T Load<T>(string root, Stream stream)
        {
            T deserializedObject;
            using (XmlReader reader = XmlReader.Create(stream, ReaderSettings))
            {
                deserializedObject = (T)GetSerializer(typeof(T), root).Deserialize(reader);
            }

            (deserializedObject as IXmlSerializable)?.OnDeserializationComplete();
            return deserializedObject;
        }

        private static XmlSerializer GetSerializer(Type type, string root)
        {
            return Serializers.GetOrAdd((type, root), key => new XmlSerializer(key.Type, new XmlRootAttribute(key.Root)));
        }
    }
}
