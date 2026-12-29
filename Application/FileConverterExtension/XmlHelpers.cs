// <copyright file="XmlHelpers.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverterExtension
{
    using System;
    using System.Collections.Concurrent;
    using System.IO;
    using System.Xml;
    using System.Xml.Serialization;

    public class XmlHelpers
    {
        // .NET doesn't cache the serializers created with a root attribute: each one generates an assembly that stays loaded until the end of
        // the process, which is the explorer for the extension.
        private static readonly ConcurrentDictionary<Tuple<Type, string>, XmlSerializer> Serializers = new ConcurrentDictionary<Tuple<Type, string>, XmlSerializer>();

        public static void LoadFromFile<T>(string root, string path, out T deserializedObject)
        {
            if (string.IsNullOrEmpty(path))
            {
                throw new ArgumentNullException(nameof(path));
            }

            XmlSerializer serializer = GetSerializer(typeof(T), root);

            using (StreamReader reader = new StreamReader(path))
            {
                XmlReaderSettings xmlReaderSettings = new XmlReaderSettings
                {
                    IgnoreWhitespace = true,
                    IgnoreComments = true
                };

                using (XmlReader xmlReader = XmlReader.Create(reader, xmlReaderSettings))
                {
                    deserializedObject = (T)serializer.Deserialize(xmlReader);
                }
            }
        }
        
        public static void SaveToFile<T>(string root, string path, T objectToSerialize)
        {
            if (string.IsNullOrEmpty(path))
            {
                throw new ArgumentNullException(nameof(path));
            }

            if (objectToSerialize == null)
            {
                throw new ArgumentNullException(nameof(objectToSerialize));
            }
            
            XmlSerializer serializer = GetSerializer(typeof(T), root);

            using (StreamWriter writer = new StreamWriter(path))
            {
                XmlWriterSettings xmlWriterSettings = new XmlWriterSettings
                {
                    Indent = true,
                    IndentChars = "    "
                };

                using (XmlWriter xmlWriter = XmlWriter.Create(writer, xmlWriterSettings))
                {
                    serializer.Serialize(xmlWriter, objectToSerialize);
                }
            }
        }

        private static XmlSerializer GetSerializer(Type type, string root)
        {
            return Serializers.GetOrAdd(Tuple.Create(type, root), key => new XmlSerializer(key.Item1, new XmlRootAttribute(key.Item2)));
        }
    }
}